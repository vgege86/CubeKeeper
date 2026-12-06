using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Game;
using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.State;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Players;

/// <summary>Dónde estaba un jugador la última vez que se le vio (al desconectarse).</summary>
public sealed record LastSeen(string Player, int Dimension, int X, int Y, int Z, DateTimeOffset At);

/// <summary>
/// Posiciones de los jugadores, preguntadas al servidor desde un solo sitio para todo el panel: cada
/// <see cref="WatchedInterval"/> si alguien tiene abierto el mapa en vivo y cada <see cref="IdleInterval"/> si no
/// (para saber dónde estaba cada uno al desconectarse). Con nadie conectado no pregunta nada.
/// </summary>
public sealed class LivePositions : BackgroundService
{
    public static readonly TimeSpan WatchedInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(30);

    private readonly PlayerPositionService _positions;
    private readonly IPlayerPresence _presence;
    private readonly IServerController _server;
    private readonly BackupService _backups;
    private readonly AppStateStore _state;
    private readonly TimeProvider _time;
    private readonly ILogger<LivePositions> _logger;
    private readonly SemaphoreSlim _poll = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (PlayerPosition Position, DateTimeOffset At)> _lastKnown = new(StringComparer.Ordinal);
    private int _watchers;

    public LivePositions(PlayerPositionService positions, IPlayerPresence presence, IServerController server, BackupService backups,
        AppStateStore state, TimeProvider time, ILogger<LivePositions> logger)
    {
        _positions = positions;
        _presence = presence;
        _server = server;
        _backups = backups;
        _state = state;
        _time = time;
        _logger = logger;
        _presence.Changed += OnPresenceChanged;
    }

    /// <summary>Última vuelta: dónde está cada jugador conectado.</summary>
    public IReadOnlyList<PlayerLocation> Current { get; private set; } = [];

    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>Hay posiciones nuevas.</summary>
    public event Action? Updated;

    /// <summary>Alguien ha salido y se ha apuntado dónde estaba.</summary>
    public event Action? LastSeenChanged;

    /// <summary>Mientras no se libere, se pregunta cada <see cref="WatchedInterval"/>.</summary>
    public IDisposable Watch()
    {
        Interlocked.Increment(ref _watchers);
        Wake();
        return new Watcher(this);
    }

    /// <summary>Dónde estaban los que ya no están (del mundo activo), del más reciente al más antiguo.</summary>
    public async Task<IReadOnlyList<LastSeen>> LastSeenAsync(CancellationToken ct = default)
    {
        var world = await _backups.GetWorldNameAsync(ct).ConfigureAwait(false);
        return _state.Current.LastSeen.TryGetValue(world, out var list) ? list.OrderByDescending(l => l.At).ToList() : [];
    }

    /// <summary>Pregunta ya (por ejemplo, justo después de llevar a alguien).</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await _poll.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            IReadOnlyList<PlayerLocation> current = [];
            if (_server.Snapshot.Status.IsProcessAlive() && _presence.Online.Count > 0)
            {
                current = await _positions.LocateAllAsync(ct).ConfigureAwait(false);
            }
            var now = _time.GetUtcNow();
            lock (_gate)
            {
                foreach (var l in current)
                {
                    _lastKnown[l.Name] = (l.Position, now);
                }
            }
            var changed = current.Count > 0 || Current.Count > 0;
            Current = current;
            UpdatedAt = now;
            if (changed)
            {
                Updated?.Invoke();
            }
        }
        finally
        {
            _poll.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Un fallo de una vuelta (el servidor reiniciándose, una orden cancelada…) no puede parar el servicio ni el panel.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _logger.LogDebug(ex, "No se pudieron leer las posiciones");
            }
            var interval = Volatile.Read(ref _watchers) > 0 ? WatchedInterval : IdleInterval;
            try
            {
                await _wake.WaitAsync(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private void OnPresenceChanged() => _ = SaveLeaversAsync();

    /// <summary>Apunta dónde estaban los que ya no están conectados.</summary>
    internal async Task SaveLeaversAsync()
    {
        try
        {
            var online = _presence.Online.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            List<LastSeen> left;
            lock (_gate)
            {
                left = _lastKnown.Where(k => !online.Contains(k.Key))
                    .Select(k =>
                    {
                        var (x, y, z) = k.Value.Position.Feet;
                        return new LastSeen(k.Key, k.Value.Position.Dimension, x, y, z, k.Value.At);
                    })
                    .ToList();
                foreach (var l in left)
                {
                    _lastKnown.Remove(l.Player);
                }
            }
            if (online.Count > 0)
            {
                Wake(); // alguien ha entrado: que salga en el mapa cuanto antes
            }
            if (left.Count == 0)
            {
                return;
            }
            var world = await _backups.GetWorldNameAsync().ConfigureAwait(false);
            _state.Update(s =>
            {
                var all = new Dictionary<string, List<LastSeen>>(s.LastSeen, StringComparer.Ordinal);
                var list = all.TryGetValue(world, out var existing) ? existing.ToList() : [];
                foreach (var l in left)
                {
                    list.RemoveAll(e => e.Player == l.Player);
                    list.Add(l);
                }
                all[world] = list;
                return s with { LastSeen = all };
            });
            _logger.LogInformation("Última posición apuntada: {Players}", string.Join(", ", left.Select(l => $"{l.Player} {l.X} {l.Y} {l.Z}")));
            LastSeenChanged?.Invoke();
        }
#pragma warning disable CA1031 // Se llama sin esperar desde un evento: un fallo no puede escaparse.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogWarning(ex, "No se pudo apuntar dónde estaban los que han salido");
        }
    }

    public override void Dispose()
    {
        _presence.Changed -= OnPresenceChanged;
        base.Dispose();
    }

    private sealed class Watcher(LivePositions owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Interlocked.Decrement(ref owner._watchers);
            }
        }
    }
}
