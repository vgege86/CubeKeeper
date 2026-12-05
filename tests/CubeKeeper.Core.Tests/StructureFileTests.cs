using System.Buffers.Binary;
using System.Text;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

public class StructureFileTests
{
    private static byte[] Nbt(bool withStructure, int x = 5, int y = 3, int z = 7)
    {
        var ms = new MemoryStream();
        void B(byte b) => ms.WriteByte(b);
        void I(int v) { var s = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(s, v); ms.Write(s); }
        void S(string v) { var bytes = Encoding.UTF8.GetBytes(v); var s = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)bytes.Length); ms.Write(s); ms.Write(bytes); }
        B(10); S("");
        B(3); S("format_version"); I(1);
        B(8); S("nota"); S("hola");
        B(4); S("largo"); ms.Write(new byte[8]);
        B(7); S("bytes"); I(2); B(1); B(2);
        B(11); S("ints"); I(2); I(1); I(2);
        B(9); S("size"); B(3); I(3); I(x); I(y); I(z);
        if (withStructure)
        {
            B(10); S("structure"); B(9); S("vacia"); B(0); I(0); B(0);
        }
        B(0);
        return ms.ToArray();
    }

    [Fact]
    public void Reads_the_size_of_a_structure()
    {
        Assert.Equal(new StructureSize(5, 3, 7), StructureFile.TryReadSize(Nbt(true)));
        Assert.Equal("5×3×7", StructureFile.TryReadSize(Nbt(true))!.ToString());
    }

    [Fact]
    public void Rejects_other_content()
    {
        Assert.Null(StructureFile.TryReadSize(Nbt(false)));
        Assert.Null(StructureFile.TryReadSize(Nbt(true, x: 0)));
        Assert.Null(StructureFile.TryReadSize(Nbt(true)[..20]));
        Assert.Null(StructureFile.TryReadSize("GRANJA"u8));
        Assert.Null(StructureFile.TryReadSize([]));
    }

    [Theory]
    [InlineData("mystructure:granja", "granja")]
    [InlineData("Casa de Lucía", "casa_de_lucia")]
    [InlineData("  ¡¡!! ", "estructura")]
    [InlineData("granja-v2.mcstructure", "granja_v2_mcstructure")]
    public void Turns_any_text_into_a_valid_name(string text, string expected)
    {
        Assert.Equal(expected, StructureFile.ToName(text));
        Assert.Null(StructureFile.ValidateName(StructureFile.ToName(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Granja")]
    [InlineData("casa nueva")]
    [InlineData("../fuera")]
    public void Validates_names(string name) => Assert.NotNull(StructureFile.ValidateName(name));
}
