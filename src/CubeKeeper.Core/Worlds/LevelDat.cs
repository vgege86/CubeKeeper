namespace CubeKeeper.Core.Worlds;

/// <summary>
/// El <c>level.dat</c> de un mundo de Bedrock: 8 bytes de cabecera (versión y longitud) y después NBT little-endian.
/// </summary>
public static class LevelDat
{
    /// <summary>La semilla del mundo (<c>RandomSeed</c>), o null si el archivo no la tiene o está dañado.</summary>
    public static long? TryReadSeed(ReadOnlySpan<byte> data)
    {
        // La cabecera lleva la versión (que puede ser 10, igual que el byte de un compuesto NBT) y la longitud de lo que
        // sigue: se reconoce por la longitud.
        var hasHeader = data.Length > 8 &&
            System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data[4..8]) == data.Length - 8;
        var nbt = hasHeader ? data[8..] : data;
        try
        {
            return NbtReader.ReadRoot(nbt).GetValueOrDefault("RandomSeed") switch
            {
                long l => l,
                int i => i,
                _ => null,
            };
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
