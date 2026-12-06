using System.Text.RegularExpressions;
using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Process;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Worlds;

/// <summary>Última colocación, para poder deshacerla.</summary>
public sealed record StructurePlacementRecord(string StructureId, string Player, string Dimension, BlockBox Box, DateTimeOffset? ServerStartedAt);

/// <summary>
/// Coloca estructuras en el mundo en marcha desde la consola del servidor, que no necesita trucos ni modo creativo:
/// <list type="bullet">
/// <item>delante de un jugador (<c>structure load</c>), guardando antes lo que había en ese hueco para deshacerlo;</item>
/// <item>o solo el bloque de estructuras ya configurado (nombre, tamaño y contorno), para colocarla a mano.</item>
/// </list>
/// La posición del jugador se pide con <c>querytarget</c>.
/// </summary>
public sealed partial class StructurePlacer(
    IServerController server,
    ConsoleCommandRunner console,
    ILogger<StructurePlacer> logger)
{
    /// <summary>Estructura en memoria con lo que había antes de la última colocación (se pierde al reiniciar).</summary>
    public const string UndoName = "cubekeeper_deshacer";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private StructurePlacementRecord? _last;

    /// <summary>La última colocación, si aún se puede deshacer (no se ha reiniciado el servidor).</summary>
    public StructurePlacementRecord? LastPlacement =>
        _last is { } last && last.ServerStartedAt == server.Snapshot.StartedAt && server.Snapshot.Status.IsProcessAlive() ? last : null;

    /// <summary>
    /// Coloca la estructura delante del jugador, con giro y espejo. Antes guarda en memoria lo que había en ese hueco.
    /// Devuelve dónde ha quedado.
    /// </summary>
    public async Task<StructurePlacementRecord> PlaceAsync(string structureId, StructureSize size, string player, int rotation, string mirror, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(size);
        ValidateId(structureId);
        if (!StructurePlacement.Rotations.Contains(rotation))
        {
            throw new ArgumentException("Giro no válido.");
        }
        if (!StructurePlacement.Mirrors.Contains(mirror))
        {
            throw new ArgumentException("Espejo no válido.");
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var position = await LocateAsync(player, ct).ConfigureAwait(false);
            var box = StructurePlacement.PlaceInFront(position, size, rotation);
            var dim = position.DimensionName;
            var from = StructurePlacement.Coordinates(box.X, box.Y, box.Z);
            var to = StructurePlacement.Coordinates(box.MaxX, box.MaxY, box.MaxZ);

            await RunStructureCommandAsync($"execute in {dim} run structure save {UndoName} {from} {to} false memory true", "guardar lo que había", ct).ConfigureAwait(false);
            await RunStructureCommandAsync($"execute in {dim} run structure load {structureId} {from} {rotation}_degrees {mirror}", "colocar la estructura", ct).ConfigureAwait(false);

            _last = new StructurePlacementRecord(structureId, player, dim, box, server.Snapshot.StartedAt);
            logger.LogInformation("Estructura {Id} colocada junto a {Player} en {Box}", structureId, player, box);
            return _last;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deja el hueco de la última colocación como estaba.</summary>
    public async Task<StructurePlacementRecord> UndoAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var last = LastPlacement ?? throw new InvalidOperationException("No hay nada que deshacer (o el servidor se ha reiniciado desde entonces).");
            await RunStructureCommandAsync(
                $"execute in {last.Dimension} run structure load {UndoName} {StructurePlacement.Coordinates(last.Box.X, last.Box.Y, last.Box.Z)}",
                "deshacer", ct).ConfigureAwait(false);
            _last = null;
            logger.LogInformation("Deshecha la colocación de {Id}", last.StructureId);
            return last;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Pone delante del jugador un bloque de estructuras en modo Cargar con la estructura ya configurada (el contorno
    /// sale detrás del bloque, alejándose del jugador). Solo para las del paquete de CubeKeeper.
    /// </summary>
    public async Task GiveBlockAsync(string name, string player, CancellationToken ct = default)
    {
        if (StructureFile.ValidateName(name) is { } error)
        {
            throw new ArgumentException(error);
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var position = await LocateAsync(player, ct).ConfigureAwait(false);
            var (x, y, z) = StructurePlacement.InFront(position.Feet, position.Facing);
            var helper = $"{StructureService.HelperNamespace}:{name}_{StructurePlacement.HelperSuffix(position.Facing)}";
            await RunStructureCommandAsync($"execute in {position.DimensionName} run structure load {helper} {StructurePlacement.Coordinates(x, y, z)}",
                "poner el bloque", ct).ConfigureAwait(false);
            logger.LogInformation("Bloque de estructuras de {Name} puesto junto a {Player}", name, player);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Mete un bloque de estructuras en el inventario del jugador (lo mismo que escribir <c>/give</c>).</summary>
    public async Task GiveStructureBlockAsync(string player, CancellationToken ct = default)
    {
        ValidatePlayer(player);
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            throw new InvalidOperationException("El servidor no está en marcha.");
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await RunStructureCommandAsync($"give @a[name=\"{player}\"] structure_block 1", "dar el bloque", ct).ConfigureAwait(false);
            logger.LogInformation("Bloque de estructuras dado a {Player}", player);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Dónde están ahora los pies del jugador (para marcar las esquinas de lo que se quiere guardar).</summary>
    public async Task<PlayerPosition> WhereIsAsync(string player, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await LocateAsync(player, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Guarda en el mundo la construcción que hay en la caja, como si se hiciera con un bloque de estructuras en modo
    /// Guardar: queda como <c>mystructure:&lt;nombre&gt;</c> y sale en la lista de estructuras de ese mundo.
    /// </summary>
    public async Task<string> SaveAreaAsync(string name, string dimension, BlockBox box, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(box);
        if (StructureFile.ValidateName(name) is { } nameError)
        {
            throw new ArgumentException(nameError);
        }
        if (StructurePlacement.ValidateSaveBox(box) is { } boxError)
        {
            throw new ArgumentException(boxError);
        }
        if (dimension is not ("overworld" or "nether" or "the_end"))
        {
            throw new ArgumentException("Dimensión no válida.");
        }
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            throw new InvalidOperationException("El servidor no está en marcha.");
        }
        var id = $"{SavedNamespace}:{name}";
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await RunStructureCommandAsync(
                $"execute in {dimension} run structure save {id} {StructurePlacement.Coordinates(box.X, box.Y, box.Z)} {StructurePlacement.Coordinates(box.MaxX, box.MaxY, box.MaxZ)} true disk true",
                "guardar la construcción", ct).ConfigureAwait(false);
            logger.LogInformation("Construcción guardada como {Id} ({Box})", id, box);
            return id;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Pide al servidor que escriba en disco lo pendiente (<c>save hold</c> → <c>save query</c> → <c>save resume</c>),
    /// para que las estructuras recién guardadas salgan ya en la lista. Si falla, no pasa nada: saldrán más tarde.
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            return;
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var step = TimeSpan.FromSeconds(5);
            await console.RunAsync("save hold", lines => lines.Count > 0 ? "ok" : null, step, ct).ConfigureAwait(false);
            try
            {
                for (var i = 0; i < 10; i++)
                {
                    var reply = await console.RunAsync("save query", lines => lines.Count > 0 ? string.Join('\n', lines) : null, step, ct).ConfigureAwait(false);
                    if (reply.Contains("ready to be copied", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                await console.RunAsync("save resume", lines => lines.Count > 0 ? "ok" : null, step, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            logger.LogWarning(ex, "No se pudo pedir al servidor que guarde antes de leer las estructuras");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Espacio de nombres de lo guardado desde el panel (el mismo que pone el juego por defecto).</summary>
    public const string SavedNamespace = "mystructure";

    private async Task<PlayerPosition> LocateAsync(string player, CancellationToken ct)
    {
        ValidatePlayer(player);
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            throw new InvalidOperationException("El servidor no está en marcha.");
        }
        var result = await console.RunAsync($"querytarget @a[name=\"{player}\"]", lines =>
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
        return result as PlayerPosition
            ?? throw new InvalidOperationException($"«{player}» no está en el servidor ahora mismo.");
    }

    private async Task RunStructureCommandAsync(string command, string what, CancellationToken ct)
    {
        var line = await console.RunAsync(command, lines => lines.FirstOrDefault(IsStructureReply), Timeout, ct).ConfigureAwait(false);
        if (FailureReply().IsMatch(line))
        {
            throw new InvalidOperationException($"No se pudo {what}: {line}");
        }
    }

    /// <summary>
    /// La respuesta es la primera línea que no sea un evento suelto del servidor (entradas y salidas, compactación):
    /// no se sabe el texto exacto de cada versión, así que se mira solo si es un error.
    /// </summary>
    private static bool IsStructureReply(string line) =>
        !line.StartsWith("Player ", StringComparison.Ordinal) && !line.Contains("AutoCompaction", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(line);

    private static void ValidatePlayer(string player)
    {
        if (string.IsNullOrWhiteSpace(player) || player.Contains('"', StringComparison.Ordinal) || player.Any(char.IsControl))
        {
            throw new ArgumentException("Jugador no válido.");
        }
    }

    private static void ValidateId(string id)
    {
        if (!StructureId().IsMatch(id))
        {
            throw new ArgumentException("Nombre de estructura no válido.");
        }
    }

    [GeneratedRegex(@"unable|not found|error|unknown|cannot|can't|invalid|failed|syntax|no targets|not loaded|too large|does not exist", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FailureReply();

    [GeneratedRegex(@"^[a-z0-9_.\-]+:[A-Za-z0-9_.\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex StructureId();
}
