using System.Buffers.Binary;
using System.Text;

namespace CubeKeeper.Core.Worlds;

/// <summary>
/// Lector de NBT little-endian (el de Bedrock) a objetos de .NET: compuestos como
/// <see cref="Dictionary{TKey,TValue}"/> de string a object, listas como <see cref="List{T}"/> de object, y los
/// números, cadenas y arrays tal cual (byte, short, int, long, float, double, byte[], string, int[], long[]).
/// </summary>
public static class NbtReader
{
    private const int MaxDepth = 512;

    /// <summary>Lee el compuesto raíz. Lanza <see cref="InvalidDataException"/> si el contenido no es NBT válido.</summary>
    public static Dictionary<string, object?> ReadRoot(ReadOnlySpan<byte> data)
    {
        try
        {
            var p = 0;
            if (data.Length < 3 || data[p++] != 10)
            {
                throw new InvalidDataException("No empieza por un compuesto NBT.");
            }
            ReadString(data, ref p);
            return (Dictionary<string, object?>)ReadValue(data, 10, ref p, 0)!;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("NBT cortado o dañado.", ex);
        }
    }

    private static object? ReadValue(ReadOnlySpan<byte> data, byte type, ref int p, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("NBT demasiado anidado.");
        }
        switch (type)
        {
            case 1:
                return data[p++];
            case 2:
                {
                    var v = BinaryPrimitives.ReadInt16LittleEndian(data[p..]);
                    p += 2;
                    return v;
                }
            case 3:
                {
                    var v = BinaryPrimitives.ReadInt32LittleEndian(data[p..]);
                    p += 4;
                    return v;
                }
            case 4:
                {
                    var v = BinaryPrimitives.ReadInt64LittleEndian(data[p..]);
                    p += 8;
                    return v;
                }
            case 5:
                {
                    var v = BinaryPrimitives.ReadSingleLittleEndian(data[p..]);
                    p += 4;
                    return v;
                }
            case 6:
                {
                    var v = BinaryPrimitives.ReadDoubleLittleEndian(data[p..]);
                    p += 8;
                    return v;
                }
            case 7:
                {
                    var count = Count(data, p, 1);
                    var v = data.Slice(p + 4, count).ToArray();
                    p += 4 + count;
                    return v;
                }
            case 8:
                return ReadString(data, ref p);
            case 9:
                {
                    var itemType = data[p];
                    var count = Count(data, p + 1, 1);
                    p += 5;
                    // Las listas de enteros (block_indices) son las grandes: se leen de golpe.
                    if (itemType == 3)
                    {
                        if ((long)count * 4 > data.Length - p)
                        {
                            throw new InvalidDataException("Lista NBT más larga que el archivo.");
                        }
                        var ints = new int[count];
                        for (var i = 0; i < count; i++)
                        {
                            ints[i] = BinaryPrimitives.ReadInt32LittleEndian(data[(p + i * 4)..]);
                        }
                        p += count * 4;
                        return new List<object?> { ints };
                    }
                    var list = new List<object?>(Math.Min(count, 1024));
                    for (var i = 0; i < count; i++)
                    {
                        list.Add(ReadValue(data, itemType, ref p, depth + 1));
                    }
                    return list;
                }
            case 10:
                {
                    var compound = new Dictionary<string, object?>(StringComparer.Ordinal);
                    while (true)
                    {
                        var t = data[p++];
                        if (t == 0)
                        {
                            break;
                        }
                        var name = ReadString(data, ref p);
                        compound[name] = ReadValue(data, t, ref p, depth + 1);
                    }
                    return compound;
                }
            case 11:
                {
                    var count = Count(data, p, 4);
                    var v = new int[count];
                    for (var i = 0; i < count; i++)
                    {
                        v[i] = BinaryPrimitives.ReadInt32LittleEndian(data[(p + 4 + i * 4)..]);
                    }
                    p += 4 + count * 4;
                    return v;
                }
            case 12:
                {
                    var count = Count(data, p, 8);
                    var v = new long[count];
                    for (var i = 0; i < count; i++)
                    {
                        v[i] = BinaryPrimitives.ReadInt64LittleEndian(data[(p + 4 + i * 8)..]);
                    }
                    p += 4 + count * 8;
                    return v;
                }
            case 0:
                return null;
            default:
                throw new InvalidDataException($"Tipo NBT desconocido ({type}).");
        }
    }

    /// <summary>
    /// Saca la lista de enteros de una lista NBT de tipo 3. <see cref="ReadValue"/> la guarda como un único int[]
    /// dentro de la lista para no crear millones de objetos.
    /// </summary>
    public static int[]? AsIntList(object? value) => value switch
    {
        List<object?> { Count: 1 } l when l[0] is int[] ints => ints,
        List<object?> { Count: 0 } => [],
        int[] ints => ints,
        _ => null,
    };

    private static string ReadString(ReadOnlySpan<byte> data, ref int p)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(data[p..]);
        var s = Encoding.UTF8.GetString(data.Slice(p + 2, length));
        p += 2 + length;
        return s;
    }

    private static int Count(ReadOnlySpan<byte> data, int p, int itemSize)
    {
        var count = BinaryPrimitives.ReadInt32LittleEndian(data[p..]);
        if (count < 0 || (long)count * itemSize > data.Length)
        {
            throw new InvalidDataException("Longitud NBT no válida.");
        }
        return count;
    }
}
