using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Worlds;

/// <param name="Name">Nombre en la biblioteca (el mismo que tendrá en un mundo: <c>cubekeeper:nombre</c>).</param>
/// <param name="Origin">De dónde vino: «de «mundo»» o «subida».</param>
public sealed record LibraryEntry(string Name, StructureSize? Size, long Bytes, DateTimeOffset AddedAt, string? Origin);

/// <summary>
/// Biblioteca de estructuras: archivos .mcstructure en <c>/data/structures</c>, aparte de los mundos, para guardar
/// construcciones y llevarlas a cualquier mundo (aunque se borre el mundo del que salieron).
/// </summary>
public sealed class StructureLibrary(DataPaths paths, StructureService structures, ILogger<StructureLibrary> logger)
{
    private const string IndexFile = "biblioteca.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action? Changed;

    public string Directory => Path.Combine(paths.Root, "structures");

    public Task<IReadOnlyList<LibraryEntry>> ListAsync(CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<LibraryEntry>>(() =>
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return [];
            }
            var index = ReadIndex();
            var result = new List<LibraryEntry>();
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.mcstructure"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (StructureFile.ValidateName(name) is not null)
                {
                    continue;
                }
                var bytes = File.ReadAllBytes(file);
                var info = index.GetValueOrDefault(name);
                result.Add(new LibraryEntry(name, StructureFile.TryReadSize(bytes), bytes.Length,
                    info?.AddedAt ?? File.GetLastWriteTimeUtc(file), info?.Origin));
            }
            return result.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        }, ct);

    /// <summary>Contenido de una estructura de la biblioteca, o null si no existe.</summary>
    public async Task<byte[]?> ReadAsync(string name, CancellationToken ct = default)
    {
        if (StructureFile.ValidateName(name) is not null)
        {
            return null;
        }
        var file = FileFor(name);
        return File.Exists(file) ? await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false) : null;
    }

    /// <summary>Guarda en la biblioteca una estructura de un mundo.</summary>
    public async Task AddFromWorldAsync(string world, string id, StructureSource source, string name, CancellationToken ct = default)
    {
        var content = await structures.ReadAsync(world, id, source, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No se encuentra la estructura «{id}» en «{world}».");
        await SaveAsync(name, content, $"de «{world}»", ct).ConfigureAwait(false);
        logger.LogInformation("Estructura {Id} de {World} guardada en la biblioteca como {Name}", id, world, name);
    }

    /// <summary>Sube un .mcstructure a la biblioteca.</summary>
    public async Task UploadAsync(Stream content, string name, CancellationToken ct = default)
    {
        var bytes = await StructureService.ReadUploadAsync(content, ct).ConfigureAwait(false);
        await SaveAsync(name, bytes, "subida", ct).ConfigureAwait(false);
        logger.LogInformation("Estructura subida a la biblioteca como {Name}", name);
    }

    /// <summary>Lleva una estructura de la biblioteca a un mundo (copia del mundo antes). Devuelve el nombre en el juego.</summary>
    public async Task<string> CopyToWorldAsync(string name, string world, string asName, CancellationToken ct = default)
    {
        var content = await ReadAsync(name, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No hay ninguna «{name}» en la biblioteca.");
        var result = await structures.ImportAsync(world, asName, content, ct).ConfigureAwait(false);
        logger.LogInformation("Estructura {Name} de la biblioteca llevada a {World} como {Id}", name, world, result);
        return result;
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        if (StructureFile.ValidateName(name) is { } error)
        {
            throw new ArgumentException(error);
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            File.Delete(FileFor(name));
            var index = ReadIndex();
            if (index.Remove(name))
            {
                await WriteIndexAsync(index, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
        logger.LogInformation("Estructura {Name} borrada de la biblioteca", name);
    }

    private async Task SaveAsync(string name, byte[] content, string origin, CancellationToken ct)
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
            System.IO.Directory.CreateDirectory(Directory);
            var file = FileFor(name);
            if (File.Exists(file))
            {
                throw new InvalidOperationException($"Ya hay una «{name}» en la biblioteca: elige otro nombre o borra la que hay.");
            }
            var tmp = file + ".tmp";
            await File.WriteAllBytesAsync(tmp, content, ct).ConfigureAwait(false);
            File.Move(tmp, file);
            var index = ReadIndex();
            index[name] = new IndexEntry(DateTimeOffset.UtcNow, origin);
            await WriteIndexAsync(index, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    private string FileFor(string name) => Path.Combine(Directory, name + ".mcstructure");

    private sealed record IndexEntry(DateTimeOffset AddedAt, string? Origin);

    private Dictionary<string, IndexEntry> ReadIndex()
    {
        var path = Path.Combine(Directory, IndexFile);
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, IndexEntry>>(File.ReadAllText(path), Json) ?? []
                : [];
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "No se pudo leer {Path}: se ignora", path);
            return [];
        }
    }

    private async Task WriteIndexAsync(Dictionary<string, IndexEntry> index, CancellationToken ct)
    {
        var path = Path.Combine(Directory, IndexFile);
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(index, Json), ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// Vistas previas ya dibujadas, por contenido (SHA-256): la misma estructura en la biblioteca y en varios mundos se
/// dibuja una sola vez. Se guardan en memoria las últimas <see cref="Capacity"/>.
/// </summary>
public sealed class StructurePreviewCache
{
    public const int Capacity = 200;

    private readonly ConcurrentDictionary<string, byte[]?> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _order = new();

    /// <summary>
    /// PNG de la estructura (null si no se puede dibujar) con ese giro y espejo, y su huella para la caché del
    /// navegador.
    /// </summary>
    public (byte[]? Png, string ETag) Get(byte[] mcstructure, int rotation = 0, string mirror = "none")
    {
        ArgumentNullException.ThrowIfNull(mcstructure);
        if (!StructurePlacement.Rotations.Contains(rotation) || !StructurePlacement.Mirrors.Contains(mirror))
        {
            throw new ArgumentException("Giro o espejo no válidos.");
        }
        var key = $"{Convert.ToHexString(SHA256.HashData(mcstructure))[..32]}-{rotation}-{mirror}";
        if (_cache.TryGetValue(key, out var png))
        {
            return (png, key);
        }
        png = StructurePreview.RenderPng(mcstructure, rotation, mirror);
        if (_cache.TryAdd(key, png))
        {
            _order.Enqueue(key);
            while (_order.Count > Capacity && _order.TryDequeue(out var old))
            {
                _cache.TryRemove(old, out _);
            }
        }
        return (png, key);
    }
}
