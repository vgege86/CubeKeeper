using System.Net;
using System.Text;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Notifications;
using CubeKeeper.Infrastructure.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public sealed class McxboxBroadcastWatcherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ck-mx-" + Guid.NewGuid().ToString("N"));

    private const string Latest = """{"tag_name":"167","name":"Build 167","prerelease":false,"published_at":"2026-11-30T10:00:00Z"}""";

    private sealed class GitHub(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    private McxboxBroadcastWatcher Create(AppStateStore state, HttpMessageHandler handler, NotifierTests.CaptureHandler ntfy) =>
        new(new HttpClient(handler), state, Options.Create(new CubeKeeperOptions { DataPath = _root }),
            TimeProvider.System, NullLogger<McxboxBroadcastWatcher>.Instance, NotifierTests.Create(_root, ntfy));

    [Theory]
    [InlineData(Latest, 167)]
    [InlineData("""{"tag_name":"v168","published_at":null}""", 168)]
    [InlineData("""{"tag_name":"169","prerelease":true}""", null)]
    [InlineData("""{"tag_name":"nightly"}""", null)]
    [InlineData("""{"message":"Not Found"}""", null)]
    [InlineData("[]", null)]
    public void Reads_the_numbered_release(string json, int? expected) =>
        Assert.Equal(expected, McxboxBroadcastWatcher.Parse(json)?.Version);

    [Fact]
    public async Task Notifies_once_per_newer_version_and_can_be_marked_as_updated()
    {
        var state = new AppStateStore(new DataPaths(_root));
        var ntfy = new NotifierTests.CaptureHandler();
        var watcher = Create(state, new GitHub(Latest), ntfy);

        Assert.Contains("número", watcher.SetInstalledVersion("la última"));
        Assert.Contains("número", watcher.SetInstalledVersion("-3"));
        Assert.Null(watcher.MarkUpdated()); // aún no se ha mirado ninguna
        Assert.Null(watcher.SetInstalledVersion("166"));

        Assert.Equal(167, await watcher.CheckAsync());
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero), watcher.Watch.NewestPublishedAt);
        var (_, body) = Assert.Single(ntfy.Requests);
        Assert.Contains("MCXboxBroadcast 167 disponible", body);
        Assert.Contains("Tienes la 166", body);

        await watcher.CheckAsync(); // la misma versión: no se repite
        Assert.Single(ntfy.Requests);

        Assert.Equal(167, watcher.MarkUpdated());
        Assert.Equal(167, watcher.Watch.InstalledVersion);
        await watcher.CheckAsync();
        Assert.Single(ntfy.Requests);

        Assert.Null(watcher.SetInstalledVersion(""));
        Assert.Null(watcher.Watch.InstalledVersion);
    }

    [Fact]
    public async Task Without_a_version_at_home_or_with_GitHub_failing_nothing_is_notified()
    {
        var state = new AppStateStore(new DataPaths(_root));
        var ntfy = new NotifierTests.CaptureHandler();
        Assert.Equal(167, await Create(state, new GitHub(Latest), ntfy).CheckAsync());
        Assert.Empty(ntfy.Requests);

        var failing = Create(state, new GitHub("""{"message":"rate limit"}""", HttpStatusCode.Forbidden), ntfy);
        failing.SetInstalledVersion("100");
        Assert.Equal(167, await failing.CheckAsync()); // se queda con la última que vio
        Assert.Empty(ntfy.Requests);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
