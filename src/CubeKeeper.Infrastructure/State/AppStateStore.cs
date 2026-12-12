using System.Text.Json;
using CubeKeeper.Infrastructure.Configuration;

namespace CubeKeeper.Infrastructure.State;

/// <summary>Estado pequeño que debe sobrevivir a reinicios del contenedor.</summary>
public sealed record AppState
{
    /// <summary>Si el administrador quiere el servidor encendido.</summary>
    public bool DesiredRunning { get; init; }

    /// <summary>Versión de BDS copiada a /data/server.</summary>
    public string? InstalledVersion { get; init; }

    /// <summary>Quién puede entrar.</summary>
    public CubeKeeper.Core.Access.AccessMode AccessMode { get; init; } = CubeKeeper.Core.Access.AccessMode.Open;

    /// <summary>Hasta cuándo dura el modo inscripción, o null si no está activo.</summary>
    public DateTimeOffset? EnrollmentUntil { get; init; }

    /// <summary>Avisos activados.</summary>
    public CubeKeeper.Core.Notifications.NotificationKind Notifications { get; init; } = CubeKeeper.Core.Notifications.NotificationKind.Defaults;

    /// <summary>Ajustes de ntfy guardados desde el panel (si no, se usan las variables de entorno).</summary>
    public NtfySettings? Ntfy { get; init; }

    /// <summary>Tipos de aviso que ya existían la última vez (para activar por defecto los que se añadan).</summary>
    public CubeKeeper.Core.Notifications.NotificationKind? KnownNotificationKinds { get; init; }

    /// <summary>Ajustes y último resultado del mapa del mundo.</summary>
    public MapSettings Map { get; init; } = new();

    /// <summary>Última versión de BDS de la que se avisó, para no repetir el aviso.</summary>
    public string? LastNotifiedVersion { get; init; }

    /// <summary>Resultado de la última actualización (manual o programada).</summary>
    public UpdateRecord? LastUpdate { get; init; }

    /// <summary>Versión de BDS fijada desde el panel (manda sobre CUBEKEEPER_BDS_VERSION); null = la de la variable.</summary>
    public BdsPinSetting? BdsPin { get; init; }

    /// <summary>Última comprobación de una copia (que se puede restaurar).</summary>
    public BackupCheckRecord? BackupCheck { get; init; }

    /// <summary>Resultado de la última «Comprobar funciones», con la versión de BDS con la que se hizo.</summary>
    public SelfTestRecord? LastSelfTest { get; init; }

    /// <summary>Versión de BDS de la que ya se avisó al móvil que hay que volver a comprobar.</summary>
    public string? SelfTestReminderVersion { get; init; }

    /// <summary>Reinicio diario de BDS (desde el Panel).</summary>
    public RestartSettings Restart { get; init; } = new();

    public RestartRecord? LastRestart { get; init; }

    /// <summary>Vigilancia de versiones nuevas de BedrockConnect (si hay uno en casa).</summary>
    public BedrockConnectWatch BedrockConnect { get; init; } = new();

    /// <summary>Vigilancia de versiones nuevas de MCXboxBroadcast (Xbox por Amigos).</summary>
    public McxboxBroadcastWatch McxboxBroadcast { get; init; } = new();

    /// <summary>Cuenta de Microsoft conectada para descargar mundos de Realms (secretos cifrados).</summary>
    public RealmsSession? Realms { get; init; }

    /// <summary>Mientras se usa el mundo de pruebas: a qué mundo volver y sus ajustes, para dejarlos como estaban.</summary>
    public TestWorldSession? TestWorld { get; init; }

    /// <summary>Sitios guardados para llevar a los jugadores, por mundo.</summary>
    public Dictionary<string, List<CubeKeeper.Core.Game.Waypoint>> Waypoints { get; init; } = [];

    /// <summary>Por mundo: dónde estaba cada jugador al desconectarse.</summary>
    public Dictionary<string, List<CubeKeeper.Infrastructure.Players.LastSeen>> LastSeen { get; init; } = [];
}

/// <summary>Ajustes de server.properties que cambia el mundo de pruebas, con el valor que tenían antes.</summary>
public sealed record TestWorldSession(string ReturnWorld, Dictionary<string, string> SavedProperties, DateTimeOffset Since);

/// <summary>Ajustes de ntfy desde el formulario. El token va cifrado con Data Protection.</summary>
public sealed record NtfySettings(string Url, string? Topic, string? ProtectedToken, string? PanelUrl);

public sealed record MapSettings
{
    public string EngineId { get; init; } = CubeKeeper.Core.Maps.MapEngines.Unmined.Id;

    /// <summary>Comando personalizado por motor (si no hay, el de por defecto).</summary>
    public Dictionary<string, string> Commands { get; init; } = [];

    public bool Nightly { get; init; } = true;

    public string Time { get; init; } = "04:15";

    public MapRenderRecord? LastRender { get; init; }
}

public sealed record MapRenderRecord(DateTimeOffset At, string EngineId, bool Succeeded, string Message, TimeSpan Duration);

/// <summary>Sesión de Realms: token de renovación y clave de firma, ambos cifrados con Data Protection.</summary>
public sealed record RealmsSession(string ProtectedRefreshToken, string ProtectedSigningKey, string? Gamertag, string? Xuid, DateTimeOffset ConnectedAt);

public sealed record BdsPinSetting(string Version);

/// <param name="WaitForEmpty">
/// Si hay gente jugando a la hora del reinicio, esperar a que no quede nadie (avisando por el chat cada 10 minutos).
/// Sin marcar, se reinicia a la hora aunque haya alguien. Se guarda con el nombre antiguo (SkipIfPlayersOnline) para
/// que la casilla siga marcada a quien la tenía.
/// </param>
public sealed record RestartSettings(
    bool Enabled = false,
    string Time = "05:30",
    string WarningMinutes = "30,15,5,1",
    [property: System.Text.Json.Serialization.JsonPropertyName("SkipIfPlayersOnline")] bool WaitForEmpty = true);

public sealed record BedrockConnectWatch(string? InstalledVersion = null, string? NewestSeen = null, string? LastNotifiedVersion = null, DateTimeOffset? CheckedAt = null);

/// <param name="InstalledVersion">Número de versión que hay en casa (null = no se vigila).</param>
public sealed record McxboxBroadcastWatch(
    int? InstalledVersion = null,
    int? NewestSeen = null,
    DateTimeOffset? NewestPublishedAt = null,
    int? LastNotifiedVersion = null,
    DateTimeOffset? CheckedAt = null);

public sealed record RestartRecord(DateTimeOffset At, bool Restarted, string Message);

public sealed record BackupCheckRecord(DateTimeOffset At, string File, bool Ok, string Message);

/// <param name="Version">Versión de BDS en marcha al comprobar (null si no se sabía).</param>
public sealed record SelfTestRecord(DateTimeOffset At, string? Version, int Failed, int Warnings);

public sealed record UpdateRecord(DateTimeOffset At, string? From, string To, bool Succeeded, string Message);

/// <summary>Guarda <see cref="AppState"/> en /data/state.json de forma atómica.</summary>
public sealed class AppStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private readonly Lock _lock = new();
    private AppState? _cached;

    public AppStateStore(DataPaths paths)
    {
        _path = paths.StateFile;
    }

    public AppState Current
    {
        get
        {
            lock (_lock)
            {
                return _cached ??= Load();
            }
        }
    }

    public AppState Update(Func<AppState, AppState> change)
    {
        lock (_lock)
        {
            var next = change(_cached ??= Load());
            var dir = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(next, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
            _cached = next;
            return next;
        }
    }

    private AppState Load()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<AppState>(File.ReadAllText(_path)) ?? new AppState()
                : new AppState();
        }
        catch (JsonException)
        {
            return new AppState();
        }
    }
}
