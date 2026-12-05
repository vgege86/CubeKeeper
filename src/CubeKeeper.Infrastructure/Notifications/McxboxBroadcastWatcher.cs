using System.Globalization;
using System.Text.Json;
using CubeKeeper.Core.Notifications;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.State;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Notifications;

/// <summary>
/// Mira cada 6 horas la última versión publicada de MCXboxBroadcast (GitHub, numeradas: 166, 167…) y avisa una vez por
/// versión si es más nueva que la de casa. La imagen de Docker solo tiene «latest», así que CubeKeeper no puede ver qué
/// versión corre: se le dice en Avisos («Ya la he actualizado»). Cuando la Xbox se actualiza, MCXboxBroadcast suele
/// necesitar una versión nueva para seguir apareciendo en Amigos.
/// </summary>
public sealed class McxboxBroadcastWatcher(
    HttpClient http,
    AppStateStore state,
    IOptions<CubeKeeperOptions> options,
    TimeProvider time,
    ILogger<McxboxBroadcastWatcher> logger,
    Notifier? notifier = null) : BackgroundService
{
    public const string HttpClientName = "mcxboxbroadcast";
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    public McxboxBroadcastWatch Watch => state.Current.McxboxBroadcast;

    /// <summary>Guarda la versión que hay en casa (vacía = no se vigila). Devuelve un error o null.</summary>
    public string? SetInstalledVersion(string? version)
    {
        var v = version?.Trim();
        int? parsed = null;
        if (!string.IsNullOrEmpty(v))
        {
            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
            {
                return "La versión no es válida: es un número, por ejemplo 166.";
            }
            parsed = n;
        }
        state.Update(s => s with { McxboxBroadcast = s.McxboxBroadcast with { InstalledVersion = parsed } });
        return null;
    }

    /// <summary>«Ya la he actualizado»: la de casa pasa a ser la última vista. Devuelve esa versión o null si no hay.</summary>
    public int? MarkUpdated()
    {
        if (Watch.NewestSeen is not { } newest)
        {
            return null;
        }
        state.Update(s => s with { McxboxBroadcast = s.McxboxBroadcast with { InstalledVersion = newest } });
        return newest;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(4), time, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Watch.InstalledVersion is not null)
                {
                    await CheckAsync(stoppingToken).ConfigureAwait(false);
                }
                await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Consulta GitHub y avisa si hay una más nueva que la de casa. Devuelve la última publicada.</summary>
    public async Task<int?> CheckAsync(CancellationToken ct = default)
    {
        (int Version, DateTimeOffset? PublishedAt)? latest;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.GetAsync(options.Value.McxboxBroadcast.LatestReleaseUrl, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("GitHub respondió {Status} al mirar la versión de MCXboxBroadcast", (int)response.StatusCode);
                return Watch.NewestSeen;
            }
            latest = Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "No se pudo mirar la versión de MCXboxBroadcast");
            return Watch.NewestSeen;
        }
        if (latest is not { } l)
        {
            return Watch.NewestSeen;
        }
        state.Update(s => s with
        {
            McxboxBroadcast = s.McxboxBroadcast with { NewestSeen = l.Version, NewestPublishedAt = l.PublishedAt, CheckedAt = time.GetUtcNow() },
        });

        var watch = Watch;
        if (watch.InstalledVersion is not { } installed || l.Version <= installed || l.Version == watch.LastNotifiedVersion || notifier is null)
        {
            return l.Version;
        }
        var result = await notifier.NotifyAsync(new Notification(
            NotificationKind.NewVersion,
            $"MCXboxBroadcast {l.Version} disponible",
            $"Tienes la {installed}. En TrueNAS: Apps → mcxboxbroadcast → Update (o Edit → Save) para bajar la nueva. " +
            "Si la Xbox ha dejado de verlo en Amigos tras actualizarse, suele arreglarse así. Luego pulsa «Ya la he actualizado» en Avisos.",
            "mcxboxbroadcast:" + l.Version.ToString(CultureInfo.InvariantCulture),
            NotificationPriority.Default,
            "/avisos"), ct).ConfigureAwait(false);
        if (result.Sent)
        {
            state.Update(s => s with { McxboxBroadcast = s.McxboxBroadcast with { LastNotifiedVersion = l.Version } });
        }
        return l.Version;
    }

    /// <summary>Número de versión y fecha de la respuesta de releases/latest; null si no es una versión numerada.</summary>
    internal static (int Version, DateTimeOffset? PublishedAt)? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
            !int.TryParse(tag.GetString()!.TrimStart('v', 'V'), NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True))
        {
            return null;
        }
        DateTimeOffset? published = root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(p.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
        return (version, published);
    }
}
