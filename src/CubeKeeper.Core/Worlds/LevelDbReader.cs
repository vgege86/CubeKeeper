using System.Buffers.Binary;
using System.IO.Compression;

namespace CubeKeeper.Core.Worlds;

/// <summary>
/// Lector mínimo, solo de lectura, de la base de datos LevelDB de un mundo de Bedrock (carpeta <c>db</c>). Sirve para
/// sacar entradas concretas (las estructuras guardadas, <c>structuretemplate_…</c>) sin depender de librerías nativas.
/// </summary>
/// <remarks>
/// Lee las tablas (<c>.ldb</c>/<c>.sst</c>) y los registros (<c>.log</c>) y se queda, para cada clave, con la versión de
/// mayor número de secuencia (las borradas se descartan). Bedrock usa la variante de Mojang, que comprime los bloques
/// con zlib (tipo 2) o deflate sin cabecera (tipo 4); también se admiten Snappy (1) y sin comprimir (0).
/// Para no leer el mundo entero, en las tablas solo se descomprimen los bloques cuyo rango puede contener el prefijo.
/// </remarks>
public static class LevelDbReader
{
    private const ulong TableMagic = 0xdb4775248b80fb57;
    private const int LogBlockSize = 32768;

    /// <summary>Entradas vivas cuya clave empieza por <paramref name="prefix"/>.</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadPrefix(string dbDirectory, string prefix)
    {
        ArgumentNullException.ThrowIfNull(dbDirectory);
        var prefixBytes = System.Text.Encoding.UTF8.GetBytes(prefix);
        var found = new Dictionary<string, (ulong Seq, byte[]? Value)>(StringComparer.Ordinal);

        void Offer(ReadOnlySpan<byte> userKey, ulong seq, byte[]? value)
        {
            if (!userKey.StartsWith(prefixBytes))
            {
                return;
            }
            var key = System.Text.Encoding.UTF8.GetString(userKey);
            if (!found.TryGetValue(key, out var existing) || seq > existing.Seq)
            {
                found[key] = (seq, value);
            }
        }

        foreach (var file in Directory.EnumerateFiles(dbDirectory))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            byte[] data;
            try
            {
                // El servidor puede estar escribiendo: se lee lo que haya, sin bloquear el archivo.
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                data = new byte[stream.Length];
                stream.ReadExactly(data);
            }
            catch (FileNotFoundException)
            {
                continue; // Compactado y borrado mientras se leía.
            }
            try
            {
                if (ext is ".ldb" or ".sst")
                {
                    ReadTable(data, prefixBytes, Offer);
                }
                else if (ext == ".log")
                {
                    ReadLog(data, Offer);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                // Un archivo a medio escribir o dañado no impide leer los demás.
            }
        }

        return found.Where(kv => kv.Value.Value is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Value!, StringComparer.Ordinal);
    }

    private delegate void EntrySink(ReadOnlySpan<byte> userKey, ulong seq, byte[]? value);

    private static void ReadTable(byte[] file, byte[] prefix, EntrySink sink)
    {
        if (file.Length < 48 || BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(file.Length - 8)) != TableMagic)
        {
            throw new InvalidDataException("No es una tabla de LevelDB.");
        }
        var footer = file.AsSpan(file.Length - 48);
        var p = 0;
        _ = ReadVarint(footer, ref p); // metaindex
        _ = ReadVarint(footer, ref p);
        var indexOffset = (long)ReadVarint(footer, ref p);
        var indexSize = (long)ReadVarint(footer, ref p);
        var index = ReadBlock(file, indexOffset, indexSize);

        byte[]? previousLimit = null;
        foreach (var (indexKey, handle) in Entries(index))
        {
            // El bloque contiene claves en (límite anterior, límite actual]; las claves internas llevan 8 bytes de
            // secuencia al final.
            var limit = indexKey.Length >= 8 ? indexKey[..^8] : indexKey;
            var mayContain = Compare(limit, prefix) >= 0 &&
                             (previousLimit is null || !GreaterThanPrefixRange(previousLimit, prefix));
            previousLimit = limit;
            if (!mayContain)
            {
                continue;
            }
            var hp = 0;
            var offset = (long)ReadVarint(handle, ref hp);
            var size = (long)ReadVarint(handle, ref hp);
            foreach (var (internalKey, value) in Entries(ReadBlock(file, offset, size)))
            {
                if (internalKey.Length < 8)
                {
                    continue;
                }
                var tag = BinaryPrimitives.ReadUInt64LittleEndian(internalKey.AsSpan(internalKey.Length - 8));
                var type = (byte)(tag & 0xff);
                sink(internalKey.AsSpan(0, internalKey.Length - 8), tag >> 8, type == 1 ? value : null);
            }
            if (GreaterThanPrefixRange(limit, prefix))
            {
                break; // Los bloques siguientes ya están por encima del prefijo.
            }
        }
    }

    /// <summary>La clave es mayor que cualquier clave que empiece por el prefijo.</summary>
    private static bool GreaterThanPrefixRange(byte[] key, byte[] prefix) =>
        !key.AsSpan().StartsWith(prefix) && Compare(key, prefix) > 0;

    private static int Compare(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => a.SequenceCompareTo(b);

    private static byte[] ReadBlock(byte[] file, long offset, long size)
    {
        if (offset < 0 || size < 0 || offset + size + 5 > file.Length)
        {
            throw new InvalidDataException("Bloque fuera de la tabla.");
        }
        var raw = file.AsSpan((int)offset, (int)size);
        var type = file[offset + size];
        return type switch
        {
            0 => raw.ToArray(),
            1 => Snappy(raw),
            2 => Inflate(raw, raw: false),
            4 => Inflate(raw, raw: true),
            _ => throw new InvalidDataException($"Compresión de bloque desconocida ({type})."),
        };
    }

    private static byte[] Inflate(ReadOnlySpan<byte> data, bool raw)
    {
        using var input = new MemoryStream(data.ToArray());
        using Stream z = raw ? new DeflateStream(input, CompressionMode.Decompress) : new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static IEnumerable<(byte[] Key, byte[] Value)> Entries(byte[] block)
    {
        if (block.Length < 4)
        {
            yield break;
        }
        var restarts = (int)BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(block.Length - 4));
        var end = block.Length - 4 * (restarts + 1);
        if (end < 0)
        {
            throw new InvalidDataException("Bloque dañado.");
        }
        var p = 0;
        var key = Array.Empty<byte>();
        while (p < end)
        {
            var shared = (int)ReadVarint(block, ref p);
            var nonShared = (int)ReadVarint(block, ref p);
            var valueLength = (int)ReadVarint(block, ref p);
            if (shared > key.Length || p + nonShared + valueLength > end)
            {
                throw new InvalidDataException("Entrada dañada.");
            }
            var next = new byte[shared + nonShared];
            key.AsSpan(0, shared).CopyTo(next);
            block.AsSpan(p, nonShared).CopyTo(next.AsSpan(shared));
            p += nonShared;
            var value = block.AsSpan(p, valueLength).ToArray();
            p += valueLength;
            key = next;
            yield return (key, value);
        }
    }

    private static void ReadLog(byte[] file, EntrySink sink)
    {
        using var record = new MemoryStream();
        var pos = 0;
        while (pos < file.Length)
        {
            var inBlock = pos % LogBlockSize;
            if (LogBlockSize - inBlock < 7)
            {
                pos += LogBlockSize - inBlock; // Relleno al final del bloque.
                continue;
            }
            if (pos + 7 > file.Length)
            {
                break;
            }
            var length = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(pos + 4));
            var type = file[pos + 6];
            pos += 7;
            if (type == 0 && length == 0)
            {
                pos += LogBlockSize - (pos % LogBlockSize); // Bloque preasignado sin usar.
                continue;
            }
            if (pos + length > file.Length)
            {
                break; // Registro a medio escribir.
            }
            var payload = file.AsSpan(pos, length);
            pos += length;
            switch (type)
            {
                case 1: // completo
                    ApplyBatch(payload, sink);
                    record.SetLength(0);
                    break;
                case 2: // primero
                    record.SetLength(0);
                    record.Write(payload);
                    break;
                case 3: // intermedio
                    record.Write(payload);
                    break;
                case 4: // último
                    record.Write(payload);
                    ApplyBatch(record.ToArray(), sink);
                    record.SetLength(0);
                    break;
            }
        }
    }

    private static void ApplyBatch(ReadOnlySpan<byte> batch, EntrySink sink)
    {
        if (batch.Length < 12)
        {
            return;
        }
        var seq = BinaryPrimitives.ReadUInt64LittleEndian(batch);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(batch[8..]);
        var p = 12;
        for (var i = 0u; i < count && p < batch.Length; i++, seq++)
        {
            var type = batch[p++];
            var keyLength = (int)ReadVarint(batch, ref p);
            var key = batch.Slice(p, keyLength);
            p += keyLength;
            byte[]? value = null;
            if (type == 1)
            {
                var valueLength = (int)ReadVarint(batch, ref p);
                value = batch.Slice(p, valueLength).ToArray();
                p += valueLength;
            }
            sink(key, seq, value);
        }
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int p)
    {
        ulong result = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var b = data[p++];
            result |= (ulong)(b & 0x7f) << shift;
            if (b < 0x80)
            {
                return result;
            }
        }
        throw new InvalidDataException("Varint demasiado largo.");
    }

    private static byte[] Snappy(ReadOnlySpan<byte> data)
    {
        var p = 0;
        var length = (int)ReadVarint(data, ref p);
        var output = new byte[length];
        var o = 0;
        while (p < data.Length)
        {
            var tag = data[p++];
            int len, offset;
            switch (tag & 3)
            {
                case 0:
                    len = tag >> 2;
                    if (len >= 60)
                    {
                        var bytes = len - 59;
                        len = 0;
                        for (var i = 0; i < bytes; i++)
                        {
                            len |= data[p++] << (8 * i);
                        }
                    }
                    len++;
                    data.Slice(p, len).CopyTo(output.AsSpan(o));
                    p += len;
                    o += len;
                    continue;
                case 1:
                    len = 4 + ((tag >> 2) & 7);
                    offset = ((tag >> 5) << 8) | data[p++];
                    break;
                case 2:
                    len = (tag >> 2) + 1;
                    offset = BinaryPrimitives.ReadUInt16LittleEndian(data[p..]);
                    p += 2;
                    break;
                default:
                    len = (tag >> 2) + 1;
                    offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[p..]);
                    p += 4;
                    break;
            }
            if (offset <= 0 || offset > o || o + len > output.Length)
            {
                throw new InvalidDataException("Snappy dañado.");
            }
            for (var i = 0; i < len; i++, o++)
            {
                output[o] = output[o - offset];
            }
        }
        return output;
    }
}
