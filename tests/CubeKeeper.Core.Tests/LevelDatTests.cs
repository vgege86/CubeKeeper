using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

public class LevelDatTests
{
    /// <summary>level.dat mínimo: cabecera de 8 bytes (versión y longitud) y NBT little-endian con los valores dados.</summary>
    internal static byte[] Build(long? seed, bool header = true, bool asInt = false)
    {
        using var nbt = new MemoryStream();
        using (var w = new BinaryWriter(nbt, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write((byte)10);
            w.Write((short)0);
            void Name(string n)
            {
                var b = System.Text.Encoding.UTF8.GetBytes(n);
                w.Write((short)b.Length);
                w.Write(b);
            }
            w.Write((byte)8);
            Name("LevelName");
            Name("Casa");
            if (seed is { } s)
            {
                w.Write((byte)(asInt ? 3 : 4));
                Name("RandomSeed");
                if (asInt)
                {
                    w.Write((int)s);
                }
                else
                {
                    w.Write(s);
                }
            }
            w.Write((byte)0);
        }
        if (!header)
        {
            return nbt.ToArray();
        }
        using var file = new MemoryStream();
        using (var w = new BinaryWriter(file))
        {
            w.Write(10);
            w.Write((int)nbt.Length);
            w.Write(nbt.ToArray());
        }
        return file.ToArray();
    }

    [Theory]
    [InlineData(-4172144997902289642L)]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    public void Reads_the_seed_after_the_header(long seed) =>
        Assert.Equal(seed, LevelDat.TryReadSeed(Build(seed)));

    [Fact]
    public void Reads_the_seed_without_header_and_as_int() =>
        Assert.Equal(12345L, LevelDat.TryReadSeed(Build(12345, header: false, asInt: true)));

    [Fact]
    public void No_seed_or_damaged_file_gives_null()
    {
        Assert.Null(LevelDat.TryReadSeed(Build(null)));
        Assert.Null(LevelDat.TryReadSeed("fake level xxxxxxxxxxxxxxxxx"u8));
        Assert.Null(LevelDat.TryReadSeed(Build(42)[..20]));
        Assert.Null(LevelDat.TryReadSeed([]));
    }
}
