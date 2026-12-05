using System.Buffers.Binary;
using System.Text;

namespace CubeKeeper.Infrastructure.Tests;

/// <summary>Estructuras .mcstructure mínimas (NBT little-endian) para las pruebas.</summary>
internal static class StructureTestData
{
    public static byte[] Mcstructure(int x, int y, int z)
    {
        var ms = new MemoryStream();
        void B(byte b) => ms.WriteByte(b);
        void I(int v) { Span<byte> s = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(s, v); ms.Write(s); }
        void S(string v) { var bytes = Encoding.UTF8.GetBytes(v); Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)bytes.Length); ms.Write(s); ms.Write(bytes); }

        B(10); S(string.Empty);
        B(3); S("format_version"); I(1);
        B(9); S("size"); B(3); I(3); I(x); I(y); I(z);
        B(10); S("structure");
        B(9); S("block_indices"); B(9); I(2); B(3); I(1); I(0); B(3); I(1); I(-1);
        B(10); S("palette"); B(10); S("default");
        B(9); S("block_palette"); B(10); I(1); B(8); S("name"); S("minecraft:stone"); B(0);
        B(0); B(0);
        B(0);
        B(9); S("structure_world_origin"); B(3); I(3); I(0); I(64); I(0);
        B(0);
        return ms.ToArray();
    }
}
