using System.Net;
using System.Text.Json;
using CubeKeeper.Core.Access;
using CubeKeeper.Core.Notifications;
using CubeKeeper.Core.Server;
using CubeKeeper.Infrastructure.Access;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Notifications;
using CubeKeeper.Infrastructure.Persistence;
using CubeKeeper.Infrastructure.Players;
using CubeKeeper.Infrastructure.State;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public sealed class NotifierTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ck-ntfy-" + Guid.NewGuid().ToString("N"));

    internal sealed class CaptureHandler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests)
            {
                Requests.Add((request, body));
            }
            return new HttpResponseMessage(status);
        }
    }

    internal static Notifier Create(string root, CaptureHandler handler, Action<NotificationOptions>? configure = null, TimeProvider? time = null)
    {
        var options = new CubeKeeperOptions { DataPath = root };
        options.Notifications.NtfyTopic = "cubekeeper-prueba";
        options.Notifications.PanelUrl = "https://cubekeeper.alucard86.fyi/";
        configure?.Invoke(options.Notifications);
        var state = new AppStateStore(new DataPaths(root));
        return new Notifier(new HttpClient(handler), Options.Create(options), state, time ?? TimeProvider.System, NullLogger<Notifier>.Instance,
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
    }

    private static Notification Sample(NotificationKind kind = NotificationKind.ServerDown, string key = "k") =>
        new(kind, "El servidor se ha caído", "Código 139 · reintentando", key, NotificationPriority.High, "/consola");

    [Fact]
    public async Task Publishes_json_with_title_priority_and_click_link()
    {
        var handler = new CaptureHandler();
        var notifier = Create(_root, handler, o => o.NtfyToken = "tk_secreto");

        var result = await notifier.NotifyAsync(Sample());

        Assert.True(result.Sent);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://ntfy.sh/", request.RequestUri!.ToString());
        Assert.Equal("Bearer tk_secreto", request.Headers.Authorization!.ToString());
        using var json = JsonDocument.Parse(body);
        Assert.Equal("cubekeeper-prueba", json.RootElement.GetProperty("topic").GetString());
        Assert.Equal("El servidor se ha caído", json.RootElement.GetProperty("title").GetString());
        Assert.Equal(4, json.RootElement.GetProperty("priority").GetInt32());
        Assert.Equal("https://cubekeeper.alucard86.fyi/consola", json.RootElement.GetProperty("click").GetString());
    }

    [Fact]
    public async Task Respects_disabled_kinds_and_cooldown()
    {
        var handler = new CaptureHandler();
        var notifier = Create(_root, handler);

        Assert.False((await notifier.NotifyAsync(Sample(NotificationKind.PlayerJoin))).Sent); // desactivado por defecto
        Assert.True((await notifier.NotifyAsync(Sample(key: "a"))).Sent);
        Assert.False((await notifier.NotifyAsync(Sample(key: "a"))).Sent); // repetido
        Assert.True((await notifier.NotifyAsync(Sample(key: "b"))).Sent);  // otra clave

        notifier.SetEnabled(NotificationKind.Defaults & ~NotificationKind.ServerDown);
        Assert.False((await notifier.NotifyAsync(Sample(key: "c"))).Sent);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Without_topic_nothing_is_sent_and_failures_do_not_throw()
    {
        var handler = new CaptureHandler();
        var unconfigured = Create(_root, handler, o => o.NtfyTopic = null);
        Assert.False(unconfigured.Configured);
        Assert.False((await unconfigured.NotifyAsync(Sample())).Sent);
        Assert.False((await unconfigured.SendTestAsync()).Sent);
        Assert.Empty(handler.Requests);

        var failing = Create(_root, new CaptureHandler(HttpStatusCode.Forbidden));
        var result = await failing.SendTestAsync();
        Assert.False(result.Sent);
        Assert.Contains("403", result.Detail);
    }

    [Fact]
    public async Task Settings_from_the_panel_override_env_and_token_is_encrypted()
    {
        var handler = new CaptureHandler();
        var notifier = Create(_root, handler, o => o.NtfyTopic = null);
        Assert.False(notifier.Configured);

        notifier.SaveSettings("https://ntfy.casa.lan/", "cubekeeper-abc123", "tk_supersecreto", "https://cubekeeper.alucard86.fyi");

        Assert.True(notifier.Config.FromPanel);
        Assert.True(notifier.Config.HasToken);
        Assert.Equal("https://ntfy.casa.lan/cubekeeper-abc123", notifier.TopicUrl);
        Assert.DoesNotContain("tk_supersecreto", File.ReadAllText(Path.Combine(_root, "state.json")));

        Assert.True((await notifier.SendTestAsync()).Sent);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("https://ntfy.casa.lan/", request.RequestUri!.ToString());
        Assert.Equal("Bearer tk_supersecreto", request.Headers.Authorization!.ToString());
        Assert.Contains("cubekeeper-abc123", body);

        // null = conservar el token; vacío = quitarlo.
        notifier.SaveSettings("https://ntfy.casa.lan", "cubekeeper-abc123", null, null);
        Assert.True(notifier.Config.HasToken);
        notifier.SaveSettings("https://ntfy.casa.lan", "cubekeeper-abc123", "", null);
        Assert.False(notifier.Config.HasToken);

        notifier.ClearSettings();
        Assert.False(notifier.Config.FromPanel);
    }

    [Theory]
    [InlineData("ftp://ntfy", "tema", null)]
    [InlineData("https://ntfy.sh", "tema con espacios", null)]
    [InlineData("https://ntfy.sh", "acentuación", null)]
    [InlineData("https://ntfy.sh", "tema", "no-es-una-url")]
    public void Settings_are_validated(string url, string topic, string? panel)
    {
        var notifier = Create(_root, new CaptureHandler());
        Assert.Throws<ArgumentException>(() => notifier.SaveSettings(url, topic, null, panel));
    }

    [Fact]
    public async Task Access_request_during_enrollment_sends_a_notification()
    {
        await using var f = new SupervisorFixture();
        var handler = new CaptureHandler();
        var notifier = Create(f.Root, handler);
        var factory = new DbFactory(f.Paths.Database);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }
        var tracking = new PlayerTrackingService(f.Supervisor, f.Console, factory, TimeProvider.System, NullLogger<PlayerTrackingService>.Instance);
        var access = new AccessService(f.Supervisor, tracking, f.Paths, f.State, factory, TimeProvider.System, NullLogger<AccessService>.Instance, notifier);
        await tracking.StartAsync(CancellationToken.None);
        await access.StartAsync(CancellationToken.None);
        try
        {
            await f.Supervisor.StartAsync();
            await f.WaitForStatusAsync(ServerStatus.Running);
            await access.SetModeAsync(AccessMode.ApprovedOnly);
            await access.StartEnrollmentAsync(5);
            await f.Supervisor.SendCommandAsync("join Primo 2535400000000007");

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (handler.Requests.Count == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "No llegó el aviso.");
                await Task.Delay(50);
            }
            Assert.Contains("Solicitud de acceso: Primo", handler.Requests[0].Body);
        }
        finally
        {
            await access.StopAsync(CancellationToken.None);
            await tracking.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Access_request_notification_has_buttons_that_decide_once()
    {
        await using var f = new SupervisorFixture();
        var handler = new CaptureHandler();
        var notifier = Create(f.Root, handler);
        var factory = new DbFactory(f.Paths.Database);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }
        var tracking = new PlayerTrackingService(f.Supervisor, f.Console, factory, TimeProvider.System, NullLogger<PlayerTrackingService>.Instance);
        var tokens = new AccessActionTokens(TimeProvider.System);
        var access = new AccessService(f.Supervisor, tracking, f.Paths, f.State, factory, TimeProvider.System, NullLogger<AccessService>.Instance, notifier, tokens);
        await tracking.StartAsync(CancellationToken.None);
        await access.StartAsync(CancellationToken.None);
        try
        {
            await f.Supervisor.StartAsync();
            await f.WaitForStatusAsync(ServerStatus.Running);
            await access.SetModeAsync(AccessMode.ApprovedOnly);
            await access.StartEnrollmentAsync(5);
            await f.Supervisor.SendCommandAsync("join Primo 2535400000000007");

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (handler.Requests.Count == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "No llegó el aviso.");
                await Task.Delay(50);
            }
            using var json = JsonDocument.Parse(handler.Requests[0].Body);
            var actions = json.RootElement.GetProperty("actions").EnumerateArray().ToList();
            Assert.Equal(2, actions.Count);
            Assert.Equal("http", actions[0].GetProperty("action").GetString());
            Assert.Equal("POST", actions[0].GetProperty("method").GetString());
            var approveUrl = actions[0].GetProperty("url").GetString()!;
            Assert.StartsWith("https://cubekeeper.alucard86.fyi/acceso/aviso/", approveUrl);
            Assert.EndsWith("/aprobar", approveUrl);
            var token = approveUrl.Split('/')[^2];
            Assert.True(token.Length >= 40);

            var result = await access.DecideFromNotificationAsync(token, approve: true);
            Assert.Contains("aprobado como visitante", result);
            var overview = await access.GetOverviewAsync();
            Assert.Contains(overview.Approved, p => p.Xuid == "2535400000000007" && p.Permission == PermissionLevel.Visitor);
            Assert.Empty(overview.Pending);

            // El mismo enlace (y el de «Rechazar») ya no valen.
            await Assert.ThrowsAsync<InvalidOperationException>(() => access.DecideFromNotificationAsync(token, approve: false));
            await Assert.ThrowsAsync<InvalidOperationException>(() => access.DecideFromNotificationAsync("inventado", approve: true));
        }
        finally
        {
            await access.StopAsync(CancellationToken.None);
            await tracking.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void Action_links_expire_and_are_single_use()
    {
        var clock = new ManualTime();
        var tokens = new AccessActionTokens(clock);
        var a = tokens.Issue("1", "Primo");
        var b = tokens.Issue("1", "Primo");
        var c = tokens.Issue("2", "Otro");

        Assert.NotNull(tokens.Redeem(a));
        Assert.Null(tokens.Redeem(a));
        Assert.Null(tokens.Redeem(b)); // otro aviso del mismo jugador: ya se decidió

        clock.Now += AccessActionTokens.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Null(tokens.Redeem(c));
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class DbFactory(string path) : IDbContextFactory<CubeKeeperDbContext>
    {
        public CubeKeeperDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<CubeKeeperDbContext>().UseSqlite($"Data Source={path}").Options);
    }

    [Fact]
    public void New_default_kinds_are_enabled_once_for_existing_installations()
    {
        var notifier = Create(_root, new CaptureHandler());
        var state = new AppStateStore(new DataPaths(_root));
        // Como un state.json de antes: sin KnownNotificationKinds y con «Entradas y salidas» activado a mano.
        const NotificationKind old = NotificationKind.AccessRequest | NotificationKind.ServerDown | NotificationKind.PlayerJoin;
        state.Update(s => s with { Notifications = old, KnownNotificationKinds = null });
        notifier = Create(_root, new CaptureHandler());

        notifier.EnableNewDefaultKinds();
        Assert.Equal(old | NotificationKind.Maintenance, notifier.Enabled);

        notifier.SetEnabled(old);
        notifier.EnableNewDefaultKinds();
        Assert.Equal(old, notifier.Enabled);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Reminds_to_check_the_functions_once_when_BDS_changes_version()
    {
        var handler = new CaptureHandler();
        var notifier = Create(_root, handler);
        var state = new AppStateStore(new DataPaths(_root));
        var watcher = new CubeKeeper.Infrastructure.Notifications.NotificationWatcher(null!, notifier, state);

        watcher.RemindSelfTest("1.26.0.2"); // nunca comprobado: lo dice el Panel, no el móvil
        state.Update(s => s with { LastSelfTest = new SelfTestRecord(DateTimeOffset.UtcNow, "1.26.0.2", 0, 0) });
        watcher.RemindSelfTest("1.26.0.2"); // misma versión: nada
        Assert.Empty(handler.Requests);

        watcher.RemindSelfTest("1.26.10.4");
        watcher.RemindSelfTest("1.26.10.4");
        await WaitUntilAsync(() => handler.Requests.Count > 0);
        await Task.Delay(100);
        var (_, body) = Assert.Single(handler.Requests);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("Vuelve a comprobar las funciones", json.RootElement.GetProperty("title").GetString());
        Assert.Contains("1.26.10.4", json.RootElement.GetProperty("message").GetString());
        Assert.EndsWith("/comprobar", json.RootElement.GetProperty("click").GetString());
        Assert.Equal("1.26.10.4", state.Current.SelfTestReminderVersion);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
        }
    }
}
