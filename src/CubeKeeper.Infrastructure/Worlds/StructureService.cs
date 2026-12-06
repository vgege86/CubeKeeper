using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CubeKeeper.Core.Addons;
using CubeKeeper.Core.Backups;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Addons;
using CubeKeeper.Infrastructure.Backups;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Worlds;

/// <summary>De dónde sale una estructura.</summary>
public enum StructureSource
{
    /// <summary>Guardada en el mundo con un bloque de estructuras (modo Guardar).</summary>
    SavedInWorld,

    /// <summary>Copiada o subida por CubeKeeper al paquete «Estructuras de CubeKeeper» del mundo.</summary>
    CubeKeeperPack,
}

/// <param name="Id">Nombre en el juego, por ejemplo <c>mystructure:granja</c> o <c>cubekeeper:granja</c>.</param>
public sealed record StructureInfo(string Id, StructureSource Source, StructureSize? Size, long Bytes)
{
    /// <summary>Nombre sin el espacio de nombres (lo que se propone al copiarla).</summary>
    public string ShortName => StructureFile.ToName(Id);
}

/// <summary>
/// Estructuras de los mundos: las guardadas con el bloque de estructuras se leen de la base de datos del mundo y se
/// pueden descargar como .mcstructure o llevar a otro mundo. Allí van a un paquete de comportamiento propio
/// (behavior_packs/cubekeeper_estructuras/structures/cubekeeper/&lt;nombre&gt;.mcstructure), activado en el mundo, y se
/// cargan en el juego con un bloque de estructuras en modo Cargar como <c>cubekeeper:&lt;nombre&gt;</c>.
/// </summary>
/// <remarks>
/// Así no se toca la base de datos del mundo de destino (solo se lee la de origen) y colocar la estructura se hace
/// dentro del juego, viendo el contorno antes. El servidor lee los paquetes al arrancar: hay que reiniciarlo.
/// </remarks>
public sealed class StructureService(BackupService backups, ILogger<StructureService> logger)
{
    public const long MaxUploadBytes = 64L * 1024 * 1024;

    /// <summary>Carpeta del paquete en behavior_packs.</summary>
    public const string PackFolder = "cubekeeper_estructuras";

    /// <summary>
    /// Espacio de nombres de los bloques de estructuras ya configurados (uno por orientación y estructura):
    /// <c>cubekeeper_bloque:&lt;nombre&gt;_&lt;s|n|e|o&gt;</c>.
    /// </summary>
    public const string HelperNamespace = "cubekeeper_bloque";

    internal static readonly Guid PackUuid = Guid.Parse("b51b6288-f2ed-42e7-b0a3-c6d8df4c6bac");
    private static readonly Guid ModuleUuid = Guid.Parse("0395ae15-7254-4bfb-8f77-9b4375bc31d7");

    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action? Changed;

    /// <summary>Estructuras del mundo: las guardadas en él y las del paquete de CubeKeeper.</summary>
    public Task<IReadOnlyList<StructureInfo>> ListAsync(string world, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<StructureInfo>>(() =>
        {
            var dir = WorldDir(world);
            var result = new List<StructureInfo>();
            var db = Path.Combine(dir, "db");
            if (Directory.Exists(db))
            {
                foreach (var (key, value) in LevelDbReader.ReadPrefix(db, StructureFile.DbPrefix))
                {
                    result.Add(new StructureInfo(key[StructureFile.DbPrefix.Length..], StructureSource.SavedInWorld, StructureFile.TryReadSize(value), value.Length));
                }
            }
            var structures = PackStructuresDir(dir);
            if (Directory.Exists(structures))
            {
                if (Directory.EnumerateFiles(structures, "*.mcstructure").Any() && !Directory.Exists(HelpersDir(dir)))
                {
                    // Paquete de una versión anterior, sin bloques preparados: se crean ahora (valen tras reiniciar).
                    _gate.Wait(ct);
                    try
                    {
                        BumpPackAsync(dir, ct).GetAwaiter().GetResult();
                    }
                    finally
                    {
                        _gate.Release();
                    }
                }
                foreach (var file in Directory.EnumerateFiles(structures, "*.mcstructure"))
                {
                    var bytes = File.ReadAllBytes(file);
                    result.Add(new StructureInfo($"{StructureFile.Namespace}:{Path.GetFileNameWithoutExtension(file)}", StructureSource.CubeKeeperPack,
                        StructureFile.TryReadSize(bytes), bytes.Length));
                }
            }
            return result.OrderBy(s => s.Source).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
        }, ct);

    /// <summary>
    /// Cuándo cambió por última vez el paquete de estructuras del mundo (null si no hay). Si es posterior al arranque
    /// del servidor, sus estructuras todavía no se pueden cargar en el juego.
    /// </summary>
    public DateTimeOffset? PackChangedAt(string world)
    {
        var manifest = Path.Combine(WorldDir(world), "behavior_packs", PackFolder, "manifest.json");
        return File.Exists(manifest) ? File.GetLastWriteTimeUtc(manifest) : null;
    }

    /// <summary>Contenido .mcstructure de una estructura, o null si no existe.</summary>
    public Task<byte[]?> ReadAsync(string world, string id, StructureSource source, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var dir = WorldDir(world);
            if (source == StructureSource.CubeKeeperPack)
            {
                var name = StructureFile.ToName(id);
                var file = Path.Combine(PackStructuresDir(dir), name + ".mcstructure");
                return StructureFile.ValidateName(name) is null && File.Exists(file) ? File.ReadAllBytes(file) : null;
            }
            var db = Path.Combine(dir, "db");
            if (!Directory.Exists(db))
            {
                return null;
            }
            var key = StructureFile.DbPrefix + id;
            return LevelDbReader.ReadPrefix(db, key).TryGetValue(key, out var value) ? value : null;
        }, ct);

    /// <summary>
    /// Lleva una estructura de un mundo a otro (o al mismo, con otro nombre): copia del destino antes y la deja en su
    /// paquete como <c>cubekeeper:&lt;nombre&gt;</c>. Devuelve ese nombre.
    /// </summary>
    public async Task<string> CopyAsync(string fromWorld, string id, StructureSource source, string toWorld, string name, CancellationToken ct = default)
    {
        var content = await ReadAsync(fromWorld, id, source, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No se encuentra la estructura «{id}» en «{fromWorld}».");
        var result = await SaveAsync(toWorld, name, content, ct).ConfigureAwait(false);
        logger.LogInformation("Estructura {Id} de {From} copiada a {To} como {Name}", id, fromWorld, toWorld, result);
        return result;
    }

    /// <summary>Sube un archivo .mcstructure al paquete del mundo. Devuelve el nombre en el juego.</summary>
    public async Task<string> UploadAsync(string toWorld, Stream content, string name, CancellationToken ct = default)
    {
        var bytes = await ReadUploadAsync(content, ct).ConfigureAwait(false);
        var result = await SaveAsync(toWorld, name, bytes, ct).ConfigureAwait(false);
        logger.LogInformation("Estructura subida a {World} como {Name}", toWorld, result);
        return result;
    }

    /// <summary>Deja una estructura (contenido .mcstructure) en el paquete del mundo. Devuelve el nombre en el juego.</summary>
    public Task<string> ImportAsync(string toWorld, string name, byte[] content, CancellationToken ct = default) =>
        SaveAsync(toWorld, name, content, ct);

    /// <summary>Lee un archivo subido con el límite de tamaño de las estructuras.</summary>
    internal static async Task<byte[]> ReadUploadAsync(Stream content, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxUploadBytes)
            {
                throw new InvalidDataException($"El archivo supera el máximo de {MaxUploadBytes / 1024 / 1024} MB.");
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Quita una estructura del paquete de CubeKeeper (las guardadas en el mundo no se tocan).</summary>
    public async Task RemoveAsync(string world, string id, CancellationToken ct = default)
    {
        var name = StructureFile.ToName(id);
        if (StructureFile.ValidateName(name) is { } error)
        {
            throw new ArgumentException(error);
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var dir = WorldDir(world);
            var file = Path.Combine(PackStructuresDir(dir), name + ".mcstructure");
            if (!File.Exists(file))
            {
                return;
            }
            File.Delete(file);
            await BumpPackAsync(dir, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    private async Task<string> SaveAsync(string toWorld, string name, byte[] content, CancellationToken ct)
    {
        if (StructureFile.ValidateName(name) is { } nameError)
        {
            throw new ArgumentException($"Nombre no válido: {nameError}");
        }
        if (StructureFile.TryReadSize(content) is null)
        {
            throw new InvalidDataException("No parece una estructura de Bedrock (.mcstructure).");
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var dir = WorldDir(toWorld);
            if (!Directory.Exists(dir))
            {
                throw new InvalidOperationException($"El mundo «{toWorld}» todavía no existe: arráncalo una vez antes.");
            }
            await backups.CreateAsync(BackupKind.PreChange, ct, world: toWorld).ConfigureAwait(false);
            var structures = PackStructuresDir(dir);
            Directory.CreateDirectory(structures);
            var file = Path.Combine(structures, name + ".mcstructure");
            var tmp = file + ".tmp";
            await File.WriteAllBytesAsync(tmp, content, ct).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
            await BumpPackAsync(dir, ct).ConfigureAwait(false);
            return $"{StructureFile.Namespace}:{name}";
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Escribe el manifest con una versión nueva (para que las consolas vuelvan a descargarlo) y lo activa en el mundo.
    /// </summary>
    private static async Task BumpPackAsync(string worldDir, CancellationToken ct)
    {
        var packDir = Path.Combine(worldDir, "behavior_packs", PackFolder);
        Directory.CreateDirectory(packDir);
        var manifestPath = Path.Combine(packDir, "manifest.json");
        var patch = 0;
        if (File.Exists(manifestPath) && PackManifest.Parse(await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false)) is { Version.Length: 3 } old)
        {
            patch = old.Version[2] + 1;
        }
        int[] version = [1, 0, patch];
        var manifest = new JsonObject
        {
            ["format_version"] = 2,
            ["header"] = new JsonObject
            {
                ["name"] = "Estructuras de CubeKeeper",
                ["description"] = "Estructuras copiadas desde el panel. Cárgalas con un bloque de estructuras: cubekeeper:<nombre>.",
                ["uuid"] = PackUuid.ToString(),
                ["version"] = new JsonArray(version.Select(v => (JsonNode)v).ToArray()),
                ["min_engine_version"] = new JsonArray(1, 20, 0),
            },
            ["modules"] = new JsonArray(new JsonObject
            {
                ["type"] = "data",
                ["uuid"] = ModuleUuid.ToString(),
                ["version"] = new JsonArray(version.Select(v => (JsonNode)v).ToArray()),
            }),
        };
        // Bloques de estructuras ya configurados para cada estructura y orientación.
        var helpers = HelpersDir(worldDir);
        if (Directory.Exists(helpers))
        {
            Directory.Delete(helpers, recursive: true);
        }
        Directory.CreateDirectory(helpers);
        var structuresDir = PackStructuresDir(worldDir);
        if (Directory.Exists(structuresDir))
        {
            foreach (var file in Directory.EnumerateFiles(structuresDir, "*.mcstructure"))
            {
                if (StructureFile.TryReadSize(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false)) is not { } size)
                {
                    continue;
                }
                var name = Path.GetFileNameWithoutExtension(file);
                foreach (var facing in Enum.GetValues<Facing>())
                {
                    var helper = StructurePlacement.StructureBlockHelper($"{StructureFile.Namespace}:{name}", size, StructurePlacement.HelperOffset(facing, size));
                    await File.WriteAllBytesAsync(Path.Combine(helpers, $"{name}_{StructurePlacement.HelperSuffix(facing)}.mcstructure"), helper, ct).ConfigureAwait(false);
                }
            }
        }

        var tmp = manifestPath + ".tmp";
        await File.WriteAllTextAsync(tmp, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false), ct).ConfigureAwait(false);
        File.Move(tmp, manifestPath, overwrite: true);
        await AddonService.UpdatePacksJsonAsync(worldDir, PackType.Behavior, doc => doc.Enable(PackUuid, version), ct).ConfigureAwait(false);
    }

    private string WorldDir(string world)
    {
        if (WorldNames.Validate(world) is { } error)
        {
            throw new ArgumentException($"Nombre de mundo no válido: {error}");
        }
        return backups.WorldDirectory(world);
    }

    private static string HelpersDir(string worldDir) =>
        Path.Combine(worldDir, "behavior_packs", PackFolder, "structures", HelperNamespace);

    private static string PackStructuresDir(string worldDir) =>
        Path.Combine(worldDir, "behavior_packs", PackFolder, "structures", StructureFile.Namespace);
}
