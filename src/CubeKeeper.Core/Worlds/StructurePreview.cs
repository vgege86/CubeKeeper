using System.Buffers.Binary;
using System.IO.Compression;

namespace CubeKeeper.Core.Worlds;

/// <summary>
/// Vista previa de una estructura: un dibujo isométrico sencillo (cada bloque, un cubo de un color según su nombre),
/// visto desde arriba en diagonal, con la esquina +X +Z delante. Sin texturas: sirve para reconocerla de un vistazo.
/// </summary>
public static class StructurePreview
{
    /// <summary>Anchura y altura máximas a las que se intenta ajustar la imagen.</summary>
    public const int TargetWidth = 640, TargetHeight = 720;

    private const int MaxScale = 6;

    // Sombreado de cada cara: arriba, la que mira a +X (derecha) y la que mira a +Z (izquierda).
    private const double TopLight = 1.0, RightLight = 0.72, LeftLight = 0.86, EdgeLight = 0.82;

    /// <summary>PNG de la estructura, o null si no se puede leer o es demasiado grande.</summary>
    public static byte[]? RenderPng(ReadOnlySpan<byte> mcstructure, int rotation = 0, string mirror = "none") =>
        StructureBlocks.TryRead(mcstructure) is { } blocks ? RenderPng(blocks.Transform(rotation, mirror)) : null;

    public static byte[] RenderPng(StructureBlocks blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var (w, h, rgba) = Render(blocks);
        return Png.Encode(w, h, rgba);
    }

    /// <summary>Píxeles RGBA de la vista previa (para las pruebas).</summary>
    public static (int Width, int Height, byte[] Rgba) Render(StructureBlocks blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var (sx, sy, sz) = (blocks.Size.X, blocks.Size.Y, blocks.Size.Z);
        // Un cubo ocupa 4s × 4s píxeles: rombo de arriba de 4s × 2s y dos caras de 2s × 2s (más la inclinación).
        var s = Math.Clamp(Math.Min(TargetWidth / (2 * (sx + sz)), TargetHeight / (sx + sz + 2 * sy)), 1, MaxScale);
        var width = 2 * s * (sx + sz);
        var height = s * (sx + sz) + 2 * s * sy;
        var ox = 2 * s * (sz - 1);
        var oy = 2 * s * (sy - 1);
        var mask = CubeMask(s);
        var cube = 4 * s;

        var colors = blocks.Palette.Select(BlockColors.For).ToArray();
        var pixels = new byte[width * height * 4];

        bool Opaque(int x, int y, int z) =>
            x < sx && y < sy && z < sz && blocks[x, y, z] is var i and >= 0 && colors[i] is { IsOpaque: true };

        // Pintar de atrás adelante: x, y, z crecientes. Un cubo solo puede tapar a otro con coordenadas menores o iguales.
        for (var x = 0; x < sx; x++)
        {
            for (var y = 0; y < sy; y++)
            {
                for (var z = 0; z < sz; z++)
                {
                    var index = blocks[x, y, z];
                    if (index < 0 || colors[index] is not { } color)
                    {
                        continue;
                    }
                    var showTop = !Opaque(x, y + 1, z);
                    var showRight = !Opaque(x + 1, y, z);
                    var showLeft = !Opaque(x, y, z + 1);
                    if (!showTop && !showRight && !showLeft)
                    {
                        continue;
                    }
                    var top = color.Shade(TopLight);
                    var topEdge = color.Shade(TopLight * EdgeLight);
                    var right = color.Shade(RightLight);
                    var left = color.Shade(LeftLight);
                    var px0 = ox + 2 * s * (x - z);
                    var py0 = oy + s * (x + z) - 2 * s * y;
                    for (var py = 0; py < cube; py++)
                    {
                        var row = (py0 + py) * width;
                        for (var px = 0; px < cube; px++)
                        {
                            var face = mask[py * cube + px];
                            Rgba c;
                            switch (face)
                            {
                                case Face.Top when showTop: c = top; break;
                                case Face.TopEdge when showTop: c = topEdge; break;
                                case Face.Right when showRight: c = right; break;
                                case Face.Left when showLeft: c = left; break;
                                default: continue;
                            }
                            Blend(pixels, (row + px0 + px) * 4, c);
                        }
                    }
                }
            }
        }
        return (width, height, pixels);
    }

    private enum Face : byte
    {
        None,
        Top,
        TopEdge,
        Left,
        Right,
    }

    /// <summary>Qué cara del cubo cae en cada píxel de su cuadro de 4s × 4s.</summary>
    private static Face[] CubeMask(int s)
    {
        var size = 4 * s;
        var mask = new Face[size * size];
        for (var py = 0; py < size; py++)
        {
            for (var px = 0; px < size; px++)
            {
                double u = px + 0.5, v = py + 0.5;
                var d = Math.Abs(u - 2 * s) / (2.0 * s) + Math.Abs(v - s) / s;
                Face face;
                if (d <= 1)
                {
                    // Un borde de un píxel en el rombo de arriba marca la cuadrícula de bloques (si cabe).
                    face = s >= 2 && d > 1 - 1.0 / s ? Face.TopEdge : Face.Top;
                }
                else if (u < 2 * s)
                {
                    face = v >= s + u / 2 && v <= 3 * s + u / 2 ? Face.Left : Face.None;
                }
                else
                {
                    var edge = 2 * s - (u - 2 * s) / 2;
                    face = v >= edge && v <= edge + 2 * s ? Face.Right : Face.None;
                }
                mask[py * size + px] = face;
            }
        }
        return mask;
    }

    private static void Blend(byte[] pixels, int i, Rgba c)
    {
        if (c.A == 255 || pixels[i + 3] == 0)
        {
            pixels[i] = c.R;
            pixels[i + 1] = c.G;
            pixels[i + 2] = c.B;
            pixels[i + 3] = c.A == 255 ? (byte)255 : c.A;
            return;
        }
        var a = c.A / 255.0;
        pixels[i] = (byte)(c.R * a + pixels[i] * (1 - a));
        pixels[i + 1] = (byte)(c.G * a + pixels[i + 1] * (1 - a));
        pixels[i + 2] = (byte)(c.B * a + pixels[i + 2] * (1 - a));
        pixels[i + 3] = (byte)Math.Max(pixels[i + 3], c.A);
    }
}

/// <summary>Codificador PNG mínimo (RGBA de 8 bits, sin filtros).</summary>
public static class Png
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if (width <= 0 || height <= 0 || rgba.Length != width * height * 4)
        {
            throw new ArgumentException("Tamaño de imagen no válido.");
        }
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits por canal
        header[9] = 6; // RGBA
        WriteChunk(output, "IHDR", header);

        using (var compressed = new MemoryStream())
        {
            using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                var stride = width * 4;
                for (var y = 0; y < height; y++)
                {
                    z.WriteByte(0); // sin filtro
                    z.Write(rgba, y * stride, stride);
                }
            }
            WriteChunk(output, "IDAT", compressed.ToArray());
        }
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
        output.Write(four);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = Crc(Crc(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(four, crc);
        output.Write(four);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
