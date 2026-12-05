using System.Buffers.Binary;
using System.Text;

namespace CubeKeeper.Core.Worlds;

/// <summary>Medidas de una estructura (en bloques).</summary>
public sealed record StructureSize(int X, int Y, int Z)
{
    public override string ToString() => $"{X}×{Y}×{Z}";
}

/// <summary>
/// Archivos <c>.mcstructure</c> (lo que guarda el bloque de estructuras): NBT little-endian con un compuesto raíz que
/// lleva <c>size</c> (3 enteros) y <c>structure</c>. Es el mismo contenido que el mundo guarda en
/// <c>structuretemplate_&lt;espacio&gt;:&lt;nombre&gt;</c>.
/// </summary>
public static class StructureFile
{
    /// <summary>Prefijo de las claves de las estructuras en la base de datos del mundo.</summary>
    public const string DbPrefix = "structuretemplate_";

    /// <summary>Espacio de nombres de las estructuras que copia CubeKeeper (en el juego: <c>cubekeeper:nombre</c>).</summary>
    public const string Namespace = "cubekeeper";

    public const int MaxNameLength = 40;

    /// <summary>Medidas si el contenido es una estructura válida; null si no lo parece.</summary>
    public static StructureSize? TryReadSize(ReadOnlySpan<byte> data)
    {
        try
        {
            var p = 0;
            if (data.Length < 3 || data[p++] != 10)
            {
                return null;
            }
            SkipString(data, ref p); // nombre del compuesto raíz (vacío)
            StructureSize? size = null;
            var hasStructure = false;
            while (true)
            {
                var type = data[p++];
                if (type == 0)
                {
                    break;
                }
                var name = ReadString(data, ref p);
                if (name == "size" && type == 9 && data[p] == 3)
                {
                    var count = BinaryPrimitives.ReadInt32LittleEndian(data[(p + 1)..]);
                    if (count == 3)
                    {
                        var x = BinaryPrimitives.ReadInt32LittleEndian(data[(p + 5)..]);
                        var y = BinaryPrimitives.ReadInt32LittleEndian(data[(p + 9)..]);
                        var z = BinaryPrimitives.ReadInt32LittleEndian(data[(p + 13)..]);
                        size = new StructureSize(x, y, z);
                    }
                }
                else if (name == "structure" && type == 10)
                {
                    hasStructure = true;
                }
                Skip(data, type, ref p);
            }
            return hasStructure && size is { X: > 0, Y: > 0, Z: > 0 } ? size : null;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Convierte un nombre cualquiera en uno válido para <c>cubekeeper:…</c> (minúsculas, cifras y _).</summary>
    public static string ToName(string? text)
    {
        var raw = (text ?? string.Empty).Trim();
        var colon = raw.LastIndexOf(':');
        if (colon >= 0)
        {
            raw = raw[(colon + 1)..];
        }
        raw = raw.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in raw.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
            {
                sb.Append(c);
            }
            else if (c is ' ' or '-' or '.')
            {
                sb.Append('_');
            }
        }
        var name = sb.ToString().Trim('_');
        if (name.Length > MaxNameLength)
        {
            name = name[..MaxNameLength];
        }
        return name.Length == 0 ? "estructura" : name;
    }

    /// <summary>Mensaje de error si el nombre no vale para <c>cubekeeper:…</c>.</summary>
    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "Escribe un nombre.";
        }
        if (name.Length > MaxNameLength)
        {
            return $"Como mucho {MaxNameLength} caracteres.";
        }
        return name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
            ? null
            : "Solo minúsculas sin tildes, cifras y _ (así lo pide el juego).";
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int p)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(data[p..]);
        var s = Encoding.UTF8.GetString(data.Slice(p + 2, length));
        p += 2 + length;
        return s;
    }

    private static void SkipString(ReadOnlySpan<byte> data, ref int p) =>
        p += 2 + BinaryPrimitives.ReadUInt16LittleEndian(data[p..]);

    private static void Skip(ReadOnlySpan<byte> data, byte type, ref int p, int depth = 0)
    {
        if (depth > 512)
        {
            throw new InvalidDataException("NBT demasiado anidado.");
        }
        switch (type)
        {
            case 1: p += 1; break;
            case 2: p += 2; break;
            case 3: case 5: p += 4; break;
            case 4: case 6: p += 8; break;
            case 7: p += 4 + Count(data, p, 1); break;
            case 8: SkipString(data, ref p); break;
            case 9:
                {
                    var itemType = data[p];
                    var count = Count(data, p + 1, 0);
                    p += 5;
                    for (var i = 0; i < count; i++)
                    {
                        Skip(data, itemType, ref p, depth + 1);
                    }
                    break;
                }
            case 10:
                while (true)
                {
                    var t = data[p++];
                    if (t == 0)
                    {
                        break;
                    }
                    SkipString(data, ref p);
                    Skip(data, t, ref p, depth + 1);
                }
                break;
            case 11: p += 4 + 4 * Count(data, p, 4); break;
            case 12: p += 4 + 8 * Count(data, p, 8); break;
            default: throw new InvalidDataException($"Tipo NBT desconocido ({type}).");
        }
        if (p > data.Length)
        {
            throw new InvalidDataException("NBT cortado.");
        }
    }

    private static int Count(ReadOnlySpan<byte> data, int p, int itemSize)
    {
        var count = BinaryPrimitives.ReadInt32LittleEndian(data[p..]);
        if (count < 0 || (itemSize > 0 && (long)count * itemSize > data.Length))
        {
            throw new InvalidDataException("Longitud NBT no válida.");
        }
        return count;
    }
}
