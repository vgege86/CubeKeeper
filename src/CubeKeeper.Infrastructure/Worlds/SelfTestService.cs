using System.Globalization;
using System.Text;
using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Game;
using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Game;
using CubeKeeper.Infrastructure.Players;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.State;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Worlds;

public enum SelfTestStatus
{
    Ok,
    Warning,
    Failed,
}

/// <param name="Reply">Lo que contestó el servidor (para diagnosticar).</param>
public sealed record SelfTestStep(string Name, SelfTestStatus Status, string Detail, string? Reply = null);

/// <summary>Por qué conviene volver a comprobar las funciones.</summary>
public enum SelfTestReminderReason
{
    /// <summary>No se ha comprobado nunca.</summary>
    Never,
    /// <summary>BDS ha cambiado de versión desde la última comprobación.</summary>
    VersionChanged,
    /// <summary>La última comprobación tuvo fallos.</summary>
    Failed,
}

public sealed record SelfTestReminder(SelfTestReminderReason Reason, SelfTestRecord? Last, string RunningVersion)
{
    public string Text => Reason switch
    {
        SelfTestReminderReason.Never => $"Las funciones de colocar, guardar y llevar no se han comprobado nunca con este servidor (BDS {RunningVersion}).",
        SelfTestReminderReason.VersionChanged => $"BDS ha cambiado a la {RunningVersion} y las funciones se comprobaron con la {Last?.Version ?? "?"}: una versión nueva puede cambiar cómo responde el juego.",
        _ => $"La última comprobación de funciones (BDS {Last?.Version ?? "?"}) tuvo fallos.",
    };
}

/// <summary>
/// Comprueba con el servidor de verdad lo que las pruebas automáticas no pueden: que se lee bien la posición, que las
/// órdenes funcionan desde la consola sin trucos, que el giro y el espejo de las estructuras son los que dibuja la
/// vista previa, que «Colocar delante» queda a la altura de los pies y se deshace, y que «llevar a» funciona.
/// </summary>
/// <remarks>
/// Solo en el mundo de pruebas: construye una forma pequeña encima del jugador y la borra al acabar.
/// </remarks>
public sealed class SelfTestService(
    IServerController server,
    ConsoleCommandRunner console,
    PlayerPositionService positions,
    StructurePlacer placer,
    TeleportService teleports,
    WorldService worlds,
    AppStateStore state,
    TimeProvider time,
    ILogger<SelfTestService> logger)
{
    /// <summary>Estructura de prueba (la forma: 3 × 1 × 2, de piedra con un bloque de oro en la esquina noroeste).</summary>
    public const string TestStructure = "mystructure:cubekeeper_prueba";

    internal static readonly StructureSize ShapeSize = new(3, 1, 2);

    /// <summary>Giro y espejo que se comprueban: cada uno por separado y juntos (así se ve el orden en que se aplican).</summary>
    internal static readonly (string Name, int Rotation, string Mirror)[] Orientations =
    [
        ("Giro de 90°", 90, "none"),
        ("Giro de 180°", 180, "none"),
        ("Espejo X", 0, "x"),
        ("Espejo Z", 0, "z"),
        ("Giro de 90° con espejo X", 90, "x"),
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool Running => _gate.CurrentCount == 0;

    /// <summary>Resultado de la última comprobación.</summary>
    public SelfTestRecord? Last => state.Current.LastSelfTest;

    /// <summary>Si hay que volver a comprobar con la versión de BDS en marcha; null si no hace falta o no se sabe la versión.</summary>
    public SelfTestReminder? Reminder(string? runningVersion) => Remind(Last, runningVersion);

    internal static SelfTestReminder? Remind(SelfTestRecord? last, string? runningVersion)
    {
        if (string.IsNullOrEmpty(runningVersion))
        {
            return null;
        }
        if (last is null)
        {
            return new SelfTestReminder(SelfTestReminderReason.Never, null, runningVersion);
        }
        if (last.Version is not null && last.Version != runningVersion)
        {
            return new SelfTestReminder(SelfTestReminderReason.VersionChanged, last, runningVersion);
        }
        return last.Failed > 0 ? new SelfTestReminder(SelfTestReminderReason.Failed, last, runningVersion) : null;
    }

    public async Task<IReadOnlyList<SelfTestStep>> RunAsync(string player, IProgress<SelfTestStep>? progress = null, CancellationToken ct = default)
    {
        if (!server.Snapshot.Status.IsProcessAlive())
        {
            throw new InvalidOperationException("Arranca el servidor primero.");
        }
        if (worlds.TestWorld is null)
        {
            throw new InvalidOperationException("Solo se puede en el mundo de pruebas: construye y borra bloques junto al jugador.");
        }
        if (Teleport.ValidatePlayer(player) is { } playerError)
        {
            throw new ArgumentException(playerError);
        }
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Ya hay una comprobación en marcha.");
        }
        var steps = new List<SelfTestStep>();
        void Add(SelfTestStep step)
        {
            steps.Add(step);
            progress?.Report(step);
        }
        try
        {
            // 1. Posición.
            var position = await positions.LocateAsync(player, ct).ConfigureAwait(false);
            if (position is null)
            {
                Add(new SelfTestStep("Leer la posición", SelfTestStatus.Failed, $"«{player}» no responde: ¿está conectado?"));
                return steps;
            }
            var (fx, fy, fz) = position.Feet;
            Add(new SelfTestStep("Leer la posición", SelfTestStatus.Ok,
                $"Pies en {fx}, {fy}, {fz} ({Teleport.DimensionLabel(position.Dimension)}), mirando al {FacingLabel(position.Facing)}. " +
                "Compáralo con las coordenadas del juego (Ajustes → Mostrar coordenadas): la Y de los pies es la que sale ahí.",
                string.Create(CultureInfo.InvariantCulture, $"x={position.X:0.###} y={position.Y:0.###} z={position.Z:0.###} yRot={position.YRot:0.#}")));

            var dim = position.DimensionName;
            // Zonas de trabajo encima del jugador: A para construir la forma, B para cargarla girada.
            var a = (X: fx + 2, Y: fy + 3, Z: fz + 2);
            var b = (X: fx + 2, Y: fy + 6, Z: fz + 2);
            if (b.Y + 1 > Teleport.SurfaceSearchY)
            {
                Add(new SelfTestStep("Preparar", SelfTestStatus.Failed, "Estás demasiado alto: baja al suelo y vuelve a probar."));
                return steps;
            }
            try
            {
                // 2. Órdenes desde la consola (fill y setblock necesitan trucos si las escribe un jugador).
                var fill = await TryAsync($"execute in {dim} run fill {Xyz(a.X, a.Y, a.Z)} {Xyz(a.X + ShapeSize.X - 1, a.Y, a.Z + ShapeSize.Z - 1)} stone", ct).ConfigureAwait(false);
                var set = fill.Ok ? await TryAsync($"execute in {dim} run setblock {Xyz(a.X, a.Y, a.Z)} gold_block", ct).ConfigureAwait(false) : fill;
                Add(new SelfTestStep("Órdenes desde la consola", fill.Ok && set.Ok ? SelfTestStatus.Ok : SelfTestStatus.Failed,
                    fill.Ok && set.Ok
                        ? "El servidor acepta fill y setblock desde el panel, sin trucos."
                        : "El servidor no acepta órdenes de construir desde el panel: Colocar, Deshacer y Guardar no funcionarán.",
                    $"{fill.Reply} | {set.Reply}"));
                if (!fill.Ok || !set.Ok)
                {
                    return steps;
                }

                // 3. Guardar una estructura.
                var save = await TryAsync($"execute in {dim} run structure save {TestStructure} {Xyz(a.X, a.Y, a.Z)} {Xyz(a.X + ShapeSize.X - 1, a.Y, a.Z + ShapeSize.Z - 1)} false memory true", ct).ConfigureAwait(false);
                Add(new SelfTestStep("Guardar una estructura", save.Ok ? SelfTestStatus.Ok : SelfTestStatus.Failed,
                    save.Ok ? "structure save funciona." : "structure save no funciona: no se podrán guardar construcciones con las esquinas.", save.Reply));
                if (!save.Ok)
                {
                    return steps;
                }

                // 4. Giro y espejo: dónde cae el bloque de oro.
                var results = new Dictionary<(int, string), bool>();
                foreach (var (name, rotation, mirror) in Orientations)
                {
                    await ClearAsync(dim, b, 3, 3, ct).ConfigureAwait(false);
                    var load = await TryAsync($"execute in {dim} run structure load {TestStructure} {Xyz(b.X, b.Y, b.Z)} {rotation}_degrees {mirror}", ct).ConfigureAwait(false);
                    if (!load.Ok)
                    {
                        Add(new SelfTestStep(name, SelfTestStatus.Failed, "structure load no funciona: no se podrán colocar estructuras.", load.Reply));
                        return steps;
                    }
                    var (gx, gz) = StructureBlocks.TransformCell(ShapeSize.X, ShapeSize.Z, 0, 0, rotation, mirror);
                    var found = await IsBlockAsync(dim, b.X + gx, b.Y, b.Z + gz, "gold_block", ct).ConfigureAwait(false);
                    results[(rotation, mirror)] = found.Ok;
                    var detail = found.Ok
                        ? "La estructura queda como en la vista previa."
                        : await DiagnoseAsync(dim, b, rotation, mirror, ct).ConfigureAwait(false);
                    Add(new SelfTestStep(name, found.Ok ? SelfTestStatus.Ok : SelfTestStatus.Failed, detail, found.Reply));
                }
                await ClearAsync(dim, b, 3, 3, ct).ConfigureAwait(false);

                // 5. Colocar delante, a la altura de los pies, y deshacer.
                var record = await placer.PlaceAsync(TestStructure, ShapeSize, player, 0, "none", ct).ConfigureAwait(false);
                var placed = await IsBlockAsync(dim, record.Box.X, record.Box.Y, record.Box.Z, "gold_block", ct).ConfigureAwait(false);
                var heightOk = record.Box.Y == fy;
                Add(new SelfTestStep("Colocar delante", placed.Ok && heightOk ? SelfTestStatus.Ok : SelfTestStatus.Failed,
                    placed.Ok && heightOk
                        ? $"Colocada delante, con la base a la altura de los pies (Y {record.Box.Y}). Mira en el juego: tiene que haber una forma de piedra con un bloque de oro delante de ti."
                        : $"No está donde se esperaba (oro en {record.Box.X}, {record.Box.Y}, {record.Box.Z}). Mira en el juego dónde ha quedado la forma de piedra y oro y cuéntalo.",
                    placed.Reply));
                await placer.UndoAsync(ct).ConfigureAwait(false);
                var undone = await IsBlockAsync(dim, record.Box.X, record.Box.Y, record.Box.Z, "gold_block", ct).ConfigureAwait(false);
                Add(new SelfTestStep("Deshacer", !undone.Ok ? SelfTestStatus.Ok : SelfTestStatus.Failed,
                    !undone.Ok ? "Deshacer deja el hueco como estaba." : "Después de deshacer sigue ahí el bloque de oro.", undone.Reply));
            }
            finally
            {
                // Limpiar siempre lo construido encima del jugador.
                await ClearAsync(dim, a, ShapeSize.X, ShapeSize.Z, CancellationToken.None).ConfigureAwait(false);
                await ClearAsync(dim, b, 3, 3, CancellationToken.None).ConfigureAwait(false);
                await TryAsync($"structure delete {TestStructure}", CancellationToken.None).ConfigureAwait(false);
            }

            // 6. Llevar a (a su propio sitio).
            try
            {
                await teleports.ToCoordinatesAsync(player, position.Dimension, fx, fy, fz, ct).ConfigureAwait(false);
                var after = await positions.LocateAsync(player, ct).ConfigureAwait(false);
                var ok = after is not null && after.Feet == position.Feet;
                Add(new SelfTestStep("Llevar a", ok ? SelfTestStatus.Ok : SelfTestStatus.Warning,
                    ok ? "Le ha llevado a su propio sitio y la posición coincide."
                       : $"La orden funcionó, pero ahora está en {after?.Feet.X}, {after?.Feet.Y}, {after?.Feet.Z} (¿se ha movido mientras tanto?)."));
            }
            catch (InvalidOperationException ex)
            {
                Add(new SelfTestStep("Llevar a", SelfTestStatus.Failed, "No se le puede llevar: Dónde están no podrá teletransportar.", ex.Message));
            }
            return steps;
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            Add(new SelfTestStep("Error", SelfTestStatus.Failed, ex.Message));
            return steps;
        }
        finally
        {
            logger.LogInformation("Comprobación de funciones con {Player}: {Result}", player,
                string.Join(", ", steps.Select(s => $"{s.Name}={s.Status}")));
            // Solo cuenta si llegó a hablar con el jugador (si no estaba, no se ha comprobado nada).
            if (steps.Count > 1)
            {
                var record = new SelfTestRecord(time.GetUtcNow(), server.Snapshot.RunningVersion,
                    steps.Count(s => s.Status == SelfTestStatus.Failed), steps.Count(s => s.Status == SelfTestStatus.Warning));
                state.Update(s => s with { LastSelfTest = record });
            }
            _gate.Release();
        }
    }

    /// <summary>Texto para copiar y pegar al pedir ayuda.</summary>
    public static string Report(IReadOnlyList<SelfTestStep> steps, string? version)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"Comprobación de CubeKeeper (BDS {version ?? "?"})\n");
        foreach (var s in steps)
        {
            var mark = s.Status switch { SelfTestStatus.Ok => "OK", SelfTestStatus.Warning => "AVISO", _ => "FALLA" };
            sb.Append(CultureInfo.InvariantCulture, $"[{mark}] {s.Name}: {s.Detail}");
            if (!string.IsNullOrEmpty(s.Reply))
            {
                sb.Append(CultureInfo.InvariantCulture, $" (servidor: {s.Reply})");
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Si el oro no está donde se esperaba, busca dónde ha caído para decir qué giro o espejo aplica el juego.</summary>
    private async Task<string> DiagnoseAsync(string dim, (int X, int Y, int Z) b, int rotation, string mirror, CancellationToken ct)
    {
        for (var x = 0; x < 3; x++)
        {
            for (var z = 0; z < 3; z++)
            {
                if ((await IsBlockAsync(dim, b.X + x, b.Y, b.Z + z, "gold_block", ct).ConfigureAwait(false)).Ok)
                {
                    var matches = StructurePlacement.Rotations
                        .SelectMany(r => StructurePlacement.Mirrors.Select(m => (Rotation: r, Mirror: m)))
                        .Where(o => StructureBlocks.TransformCell(ShapeSize.X, ShapeSize.Z, 0, 0, o.Rotation, o.Mirror) == (x, z))
                        .Select(o => $"{o.Rotation}° espejo {o.Mirror}");
                    return $"La vista previa no coincide con el juego: con {rotation}° y espejo {mirror}, el oro cae en ({x}, {z}) " +
                           $"de la caja, que en la vista previa sería: {string.Join(" o ", matches)}.";
                }
            }
        }
        return "No se encuentra el bloque de oro: la estructura no se ha cargado donde se esperaba.";
    }

    private async Task<(bool Ok, string Reply)> IsBlockAsync(string dim, int x, int y, int z, string block, CancellationToken ct)
    {
        // Bedrock: «Successfully found the block at …» o «The block at … is … (expected: …)».
        var reply = await console.RunAsync($"execute in {dim} run testforblock {Xyz(x, y, z)} {block}",
            lines => lines.FirstOrDefault(ConsoleReplies.IsReply), ConsoleReplies.Timeout, ct).ConfigureAwait(false);
        return (reply.Contains("Successfully found", StringComparison.OrdinalIgnoreCase), reply);
    }

    private Task ClearAsync(string dim, (int X, int Y, int Z) at, int sx, int sz, CancellationToken ct) =>
        TryAsync($"execute in {dim} run fill {Xyz(at.X, at.Y, at.Z)} {Xyz(at.X + sx - 1, at.Y, at.Z + sz - 1)} air", ct);

    private async Task<(bool Ok, string Reply)> TryAsync(string command, CancellationToken ct)
    {
        try
        {
            var reply = await console.RunAsync(command, lines => lines.FirstOrDefault(ConsoleReplies.IsReply), ConsoleReplies.Timeout, ct).ConfigureAwait(false);
            return (!ConsoleReplies.IsFailure(reply), reply);
        }
        catch (TimeoutException ex)
        {
            return (false, ex.Message);
        }
    }

    private static string Xyz(int x, int y, int z) => StructurePlacement.Coordinates(x, y, z);

    private static string FacingLabel(Facing facing) => facing switch
    {
        Facing.North => "norte",
        Facing.South => "sur",
        Facing.East => "este",
        _ => "oeste",
    };
}
