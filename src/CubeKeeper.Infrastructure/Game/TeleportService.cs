using CubeKeeper.Core.Game;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.Players;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.State;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Game;

/// <summary>
/// Llevar a un jugador a un sitio guardado, junto a otro jugador o a unas coordenadas, desde la consola del servidor
/// (sin trucos). Los sitios se guardan por mundo.
/// </summary>
public sealed class TeleportService(
    ConsoleCommandRunner console,
    PlayerPositionService positions,
    BackupService backups,
    AppStateStore state,
    ILogger<TeleportService> logger)
{
    public event Action? Changed;

    /// <summary>Sitios guardados del mundo activo.</summary>
    public async Task<IReadOnlyList<Waypoint>> ListAsync(CancellationToken ct = default)
    {
        var world = await backups.GetWorldNameAsync(ct).ConfigureAwait(false);
        return state.Current.Waypoints.TryGetValue(world, out var list) ? list.OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase).ToList() : [];
    }

    /// <summary>Guarda como sitio dónde está ahora el jugador (sus pies). Si ya había uno con ese nombre, lo cambia.</summary>
    public async Task<Waypoint> SaveHereAsync(string name, string player, CancellationToken ct = default)
    {
        ValidateName(name);
        var position = await positions.LocateAsync(player, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"«{player}» no está en el servidor ahora mismo.");
        var waypoint = Teleport.FromPosition(name, position);
        await SaveAsync(waypoint, ct).ConfigureAwait(false);
        return waypoint;
    }

    /// <summary>Guarda un sitio con coordenadas escritas a mano.</summary>
    public async Task<Waypoint> AddAsync(string name, int dimension, int x, int y, int z, CancellationToken ct = default)
    {
        ValidateName(name);
        ValidateCoordinates(dimension, x, y, z);
        var waypoint = new Waypoint(name.Trim(), dimension, x, y, z);
        await SaveAsync(waypoint, ct).ConfigureAwait(false);
        return waypoint;
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        var world = await backups.GetWorldNameAsync(ct).ConfigureAwait(false);
        state.Update(s =>
        {
            var all = new Dictionary<string, List<Waypoint>>(s.Waypoints, StringComparer.Ordinal);
            if (all.TryGetValue(world, out var list))
            {
                all[world] = list.Where(w => !string.Equals(w.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
            }
            return s with { Waypoints = all };
        });
        Changed?.Invoke();
    }

    public async Task<Waypoint> ToWaypointAsync(string player, string name, CancellationToken ct = default)
    {
        ValidatePlayer(player);
        var waypoint = (await ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.CurrentCultureIgnoreCase))
            ?? throw new InvalidOperationException($"No hay ningún sitio llamado «{name}».");
        await console.RunCheckedAsync(Teleport.ToPoint(player, waypoint.Dimension, waypoint.X, waypoint.Y, waypoint.Z), "llevarle", ct).ConfigureAwait(false);
        logger.LogInformation("{Player} llevado a {Waypoint}", player, waypoint.Name);
        return waypoint;
    }

    /// <summary>Lleva a todos los conectados a un sitio guardado (por ejemplo, a casa a la hora de cenar).</summary>
    public async Task<Waypoint> AllToWaypointAsync(string name, CancellationToken ct = default)
    {
        var waypoint = (await ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.CurrentCultureIgnoreCase))
            ?? throw new InvalidOperationException($"No hay ningún sitio llamado «{name}».");
        await console.RunCheckedAsync(Teleport.AllToPoint(waypoint.Dimension, waypoint.X, waypoint.Y, waypoint.Z), "llevarlos", ct).ConfigureAwait(false);
        logger.LogInformation("Todos llevados a {Waypoint}", waypoint.Name);
        return waypoint;
    }

    public async Task ToPlayerAsync(string player, string target, CancellationToken ct = default)
    {
        ValidatePlayer(player);
        ValidatePlayer(target);
        if (player == target)
        {
            throw new ArgumentException("Elige a otro jugador.");
        }
        await console.RunCheckedAsync(Teleport.ToPlayer(player, target), "llevarle", ct).ConfigureAwait(false);
        logger.LogInformation("{Player} llevado junto a {Target}", player, target);
    }

    /// <summary>
    /// A unas coordenadas. Sin altura, se le deja sobre el suelo (solo en la superficie). Con altura, el juego no le
    /// mueve si el sitio está ocupado por bloques.
    /// </summary>
    public async Task ToCoordinatesAsync(string player, int dimension, int x, int? y, int z, CancellationToken ct = default)
    {
        ValidatePlayer(player);
        ValidateCoordinates(dimension, x, y, z);
        if (y is { } height)
        {
            await console.RunCheckedAsync(Teleport.ToPoint(player, dimension, x, height, z), "llevarle", ct).ConfigureAwait(false);
        }
        else
        {
            if (dimension != 0)
            {
                throw new ArgumentException("En el Nether y el End hay que poner la altura (si no, acabaría encima del techo o en el vacío).");
            }
            foreach (var command in Teleport.ToSurface(player, x, z))
            {
                await console.RunCheckedAsync(command, "llevarle", ct).ConfigureAwait(false);
            }
        }
        logger.LogInformation("{Player} llevado a {X} {Y} {Z} ({Dim})", player, x, y?.ToString() ?? "suelo", z, Teleport.DimensionName(dimension));
    }

    private async Task SaveAsync(Waypoint waypoint, CancellationToken ct)
    {
        var world = await backups.GetWorldNameAsync(ct).ConfigureAwait(false);
        state.Update(s =>
        {
            var all = new Dictionary<string, List<Waypoint>>(s.Waypoints, StringComparer.Ordinal);
            var list = all.TryGetValue(world, out var existing) ? existing.ToList() : [];
            list.RemoveAll(w => string.Equals(w.Name, waypoint.Name, StringComparison.CurrentCultureIgnoreCase));
            list.Add(waypoint);
            all[world] = list;
            return s with { Waypoints = all };
        });
        logger.LogInformation("Sitio guardado en {World}: {Waypoint}", world, waypoint);
        Changed?.Invoke();
    }

    private static void ValidateName(string name)
    {
        if (Teleport.ValidateWaypointName(name) is { } error)
        {
            throw new ArgumentException(error);
        }
    }

    private static void ValidatePlayer(string player)
    {
        if (Teleport.ValidatePlayer(player) is { } error)
        {
            throw new ArgumentException(error);
        }
    }

    private static void ValidateCoordinates(int dimension, int x, int? y, int z)
    {
        if (dimension is < 0 or > 2)
        {
            throw new ArgumentException("Dimensión no válida.");
        }
        if (Teleport.ValidateCoordinates(x, y, z) is { } error)
        {
            throw new ArgumentException(error);
        }
    }
}
