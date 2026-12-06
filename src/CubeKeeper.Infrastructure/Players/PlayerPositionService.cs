using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Game;
using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Process;

namespace CubeKeeper.Infrastructure.Players;

/// <summary>Dónde está un jugador ahora mismo.</summary>
public sealed record PlayerLocation(string Name, PlayerPosition Position);

/// <summary>
/// Pregunta al servidor dónde están los jugadores (<c>querytarget</c>, uno a uno: la respuesta no lleva el nombre). Las
/// preguntas no se guardan en la Consola, porque el mapa en vivo las hace cada pocos segundos.
/// </summary>
public sealed class PlayerPositionService(IServerController server, ConsoleCommandRunner console, IPlayerPresence presence)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Posición del jugador, o null si no está en el servidor.</summary>
    public async Task<PlayerPosition?> LocateAsync(string player, CancellationToken ct = default)
    {
        if (Teleport.ValidatePlayer(player) is { } error)
        {
            throw new ArgumentException(error);
        }
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            throw new InvalidOperationException("El servidor no está en marcha.");
        }
        var result = await console.RunAsync($"querytarget {Teleport.Target(player)}", lines =>
        {
            foreach (var line in lines)
            {
                if (StructurePlacement.ParseQueryTarget(line) is { } p)
                {
                    return (object)p;
                }
                if (line.Contains("No targets matched", StringComparison.OrdinalIgnoreCase) || line.Contains("Unknown command", StringComparison.OrdinalIgnoreCase))
                {
                    return line;
                }
            }
            return null;
        }, Timeout, ct).ConfigureAwait(false);
        return result as PlayerPosition;
    }

    /// <summary>Posición de cada jugador conectado (los que no responden se saltan).</summary>
    public async Task<IReadOnlyList<PlayerLocation>> LocateAllAsync(CancellationToken ct = default)
    {
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            return [];
        }
        var result = new List<PlayerLocation>();
        foreach (var player in presence.Online.ToList())
        {
            try
            {
                if (Teleport.ValidatePlayer(player.Name) is null && await LocateAsync(player.Name, ct).ConfigureAwait(false) is { } p)
                {
                    result.Add(new PlayerLocation(player.Name, p));
                }
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
            {
                // Se ha ido o el servidor está ocupado: saldrá en la siguiente vuelta.
            }
        }
        return result;
    }
}
