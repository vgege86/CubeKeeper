using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

public class StructurePreviewTests
{
    /// <summary>Un .mcstructure como los del juego, con la paleta y las dos capas de índices.</summary>
    internal static byte[] Mcstructure(int sx, int sy, int sz, string[] palette, Func<int, int, int, int> block, Func<int, int, int, int>? water = null)
    {
        var ms = new MemoryStream();
        void B(byte b) => ms.WriteByte(b);
        void I(int v) { var s = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(s, v); ms.Write(s); }
        void S(string v) { var bytes = Encoding.UTF8.GetBytes(v); var s = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)bytes.Length); ms.Write(s); ms.Write(bytes); }
        void Layer(Func<int, int, int, int> f)
        {
            B(3); I(sx * sy * sz);
            for (var x = 0; x < sx; x++)
            {
                for (var y = 0; y < sy; y++)
                {
                    for (var z = 0; z < sz; z++)
                    {
                        I(f(x, y, z));
                    }
                }
            }
        }
        B(10); S("");
        B(3); S("format_version"); I(1);
        B(9); S("size"); B(3); I(3); I(sx); I(sy); I(sz);
        B(10); S("structure");
        B(9); S("block_indices"); B(9); I(2);
        Layer(block);
        Layer(water ?? ((_, _, _) => -1));
        B(9); S("entities"); B(10); I(0);
        B(10); S("palette");
        B(10); S("default");
        B(9); S("block_palette"); B(10); I(palette.Length);
        foreach (var name in palette)
        {
            B(8); S("name"); S(name);
            B(10); S("states"); B(1); S("upside_down_bit"); B(0); B(0);
            B(3); S("version"); I(18_000_000);
            B(0);
        }
        B(10); S("block_position_data"); B(0);
        B(0); // default
        B(0); // palette
        B(0); // structure
        B(9); S("structure_world_origin"); B(3); I(3); I(0); I(0); I(0);
        B(0);
        return ms.ToArray();
    }

    internal static (int Width, int Height, byte[] Rgba) DecodePng(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var p = 8;
        int width = 0, height = 0;
        var idat = new MemoryStream();
        while (p < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(p));
            var type = Encoding.ASCII.GetString(png, p + 4, 4);
            var data = png.AsSpan(p + 8, length);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                Assert.Equal(8, data[8]);
                Assert.Equal(6, data[9]);
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }
            p += 12 + length;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(0, bytes[y * (width * 4 + 1)]);
            Array.Copy(bytes, y * (width * 4 + 1) + 1, rgba, y * width * 4, width * 4);
        }
        return (width, height, rgba);
    }

    [Fact]
    public void Reads_palette_and_blocks_using_the_second_layer_where_the_first_is_empty()
    {
        string[] palette = ["minecraft:air", "minecraft:stone", "minecraft:water"];
        var data = Mcstructure(2, 3, 4, palette,
            (x, y, z) => y == 0 ? 1 : 0,
            (x, y, z) => y == 1 && x == 1 ? 2 : -1);
        var blocks = StructureBlocks.TryRead(data)!;

        Assert.Equal(new StructureSize(2, 3, 4), blocks.Size);
        Assert.Equal(["air", "stone", "water"], blocks.Palette);
        Assert.Equal(1, blocks[1, 0, 3]);
        Assert.Equal(2, blocks[1, 1, 2]);
        Assert.Equal(-1, blocks[0, 1, 2]); // aire: nada
        Assert.Equal(-1, blocks[0, 2, 0]);
    }

    [Fact]
    public void Rejects_content_that_is_not_a_structure()
    {
        Assert.Null(StructureBlocks.TryRead([1, 2, 3]));
        Assert.Null(StructurePreview.RenderPng(Encoding.UTF8.GetBytes("hola, esto no es NBT")));
    }

    [Fact]
    public void Renders_a_valid_png_with_the_colour_of_the_blocks()
    {
        // Un solo bloque de lana roja.
        var data = Mcstructure(1, 1, 1, ["minecraft:red_wool"], (_, _, _) => 0);
        var png = StructurePreview.RenderPng(data)!;
        var (width, height, rgba) = DecodePng(png);

        Assert.Equal(width, height); // 1×1×1: un cubo de 4s × 4s
        Assert.True(width >= 4);
        var red = BlockColors.For("red_wool")!.Value;
        // El centro del rombo de arriba es la cara superior, sin sombrear.
        var i = (width / 4 * width + width / 2) * 4;
        Assert.Equal((red.R, red.G, red.B, (byte)255), (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]));
        // Las esquinas de arriba quedan transparentes.
        Assert.Equal(0, rgba[3]);
        Assert.Equal(0, rgba[(width - 1) * 4 + 3]);
    }

    [Fact]
    public void Keeps_the_image_within_the_target_size_and_draws_hidden_blocks_the_same()
    {
        var solid = Mcstructure(16, 8, 16, ["minecraft:stone"], (_, _, _) => 0);
        var (w, h, full) = StructurePreview.Render(StructureBlocks.TryRead(solid)!);
        Assert.True(w <= StructurePreview.TargetWidth && h <= StructurePreview.TargetHeight, $"{w}×{h}");

        // Vaciar el interior no cambia la imagen: solo se ven las caras de fuera.
        var hollow = Mcstructure(16, 8, 16, ["minecraft:stone", "minecraft:air"],
            (x, y, z) => x is > 0 and < 15 && y is > 0 and < 7 && z is > 0 and < 15 ? 1 : 0);
        var (_, _, shell) = StructurePreview.Render(StructureBlocks.TryRead(hollow)!);
        Assert.Equal(full, shell);
    }

    [Fact]
    public void Large_structures_still_render_at_one_pixel_scale()
    {
        var data = Mcstructure(200, 2, 200, ["minecraft:grass_block"], (_, y, _) => y == 0 ? 0 : -1);
        var (w, h, _) = StructurePreview.Render(StructureBlocks.TryRead(data)!);
        Assert.Equal(2 * 400, w);
        Assert.Equal(400 + 4, h);
    }

    [Theory]
    [InlineData("red_wool", 161, 39, 34)]
    [InlineData("light_blue_concrete", 58, 175, 217)]
    [InlineData("oak_planks", 162, 130, 78)]
    [InlineData("dark_oak_planks", 66, 43, 20)]
    [InlineData("stone_bricks", 122, 121, 122)]
    [InlineData("redstone_block", 175, 24, 5)]
    [InlineData("cobblestone", 122, 122, 122)]
    [InlineData("sandstone", 216, 203, 155)]
    public void Colours_known_blocks(string name, int r, int g, int b)
    {
        var c = BlockColors.For(name)!.Value;
        Assert.Equal((r, g, b), (c.R, c.G, c.B));
    }

    [Fact]
    public void Air_and_markers_are_invisible_and_unknown_blocks_get_a_stable_colour()
    {
        Assert.Null(BlockColors.For("air"));
        Assert.Null(BlockColors.For("structure_void"));
        Assert.Null(BlockColors.For("light_block_15"));
        Assert.Equal(BlockColors.For("mi_mod:bloque_raro"), BlockColors.For("mi_mod:bloque_raro"));
        Assert.True(BlockColors.For("glass")!.Value.A < 255);
        Assert.True(BlockColors.For("water")!.Value.A < 255);
    }

    [Fact]
    public void Rotates_clockwise_seen_from_above_and_mirrors_before_rotating()
    {
        // 3 de ancho (X) × 1 × 2 de fondo (Z); el bloque 1 está en la esquina noroeste (x=0, z=0).
        string[] palette = ["minecraft:stone", "minecraft:gold_block"];
        var blocks = StructureBlocks.TryRead(Mcstructure(3, 1, 2, palette, (x, _, z) => x == 0 && z == 0 ? 1 : 0))!;

        var r90 = blocks.Transform(90, "none");
        Assert.Equal(new StructureSize(2, 1, 3), r90.Size);
        Assert.Equal(1, r90[1, 0, 0]); // noroeste → noreste
        var r180 = blocks.Transform(180, "none");
        Assert.Equal(1, r180[2, 0, 1]); // → sureste
        var r270 = blocks.Transform(270, "none");
        Assert.Equal(1, r270[0, 0, 2]); // → suroeste
        Assert.Equal(1, blocks.Transform(0, "x")[2, 0, 0]);
        Assert.Equal(1, blocks.Transform(0, "z")[0, 0, 1]);
        Assert.Equal(1, blocks.Transform(0, "xz")[2, 0, 1]);
        Assert.Equal(1, blocks.Transform(90, "x")[1, 0, 2]); // espejo X (→ noreste) y luego giro (→ sureste)
        Assert.Same(blocks, blocks.Transform(0, "none"));
        Assert.Throws<ArgumentOutOfRangeException>(() => blocks.Transform(45, "none"));

        // Cuatro giros de 90 vuelven a la imagen original.
        var back = blocks.Transform(90, "none").Transform(90, "none").Transform(90, "none").Transform(90, "none");
        Assert.Equal(StructurePreview.Render(blocks).Rgba, StructurePreview.Render(back).Rgba);
    }
}
