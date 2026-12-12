namespace CubeKeeper.Core.Worlds;

/// <summary>
/// Los bloques de un .mcstructure: medidas, paleta de nombres y, para cada posición, el índice en la paleta
/// (-1 = nada). Las posiciones van con Z variando más rápido: <c>(x * alto + y) * fondo + z</c>.
/// </summary>
public sealed class StructureBlocks
{
    /// <summary>Más bloques que esto no se dibujan (tardaría demasiado y la imagen no se vería).</summary>
    public const long MaxVolume = 8_000_000;

    private readonly int[] _indices;

    /// <summary>Si una estructura de estas medidas tiene vista previa.</summary>
    public static bool CanPreview(StructureSize? size) => size is { } s && (long)s.X * s.Y * s.Z <= MaxVolume;

    private StructureBlocks(StructureSize size, IReadOnlyList<string> palette, int[] indices)
    {
        Size = size;
        Palette = palette;
        _indices = indices;
    }

    public StructureSize Size { get; }

    /// <summary>Nombres de los bloques, sin <c>minecraft:</c>.</summary>
    public IReadOnlyList<string> Palette { get; }

    /// <summary>Índice en la paleta del bloque en (x, y, z), o -1 si no hay.</summary>
    public int this[int x, int y, int z] => _indices[(x * Size.Y + y) * Size.Z + z];

    /// <summary>
    /// La estructura como quedará al cargarla con ese giro (0, 90, 180 o 270 grados en el sentido de las agujas del reloj
    /// visto desde arriba) y espejo (<c>none</c>, <c>x</c>: X al revés, <c>z</c>: Z al revés, <c>xz</c>: los dos). El
    /// espejo se aplica antes del giro.
    /// </summary>
    public StructureBlocks Transform(int rotation, string mirror)
    {
        var flipX = mirror is "x" or "xz";
        var flipZ = mirror is "z" or "xz";
        if (rotation == 0 && !flipX && !flipZ)
        {
            return this;
        }
        if (rotation is not (0 or 90 or 180 or 270))
        {
            throw new ArgumentOutOfRangeException(nameof(rotation));
        }
        var (sx, sy, sz) = (Size.X, Size.Y, Size.Z);
        var size = rotation is 90 or 270 ? new StructureSize(sz, sy, sx) : Size;
        var result = new int[_indices.Length];
        for (var x = 0; x < sx; x++)
        {
            for (var z = 0; z < sz; z++)
            {
                var (nx, nz) = TransformCell(sx, sz, x, z, rotation, mirror);
                for (var y = 0; y < sy; y++)
                {
                    result[(nx * size.Y + y) * size.Z + nz] = _indices[(x * sy + y) * sz + z];
                }
            }
        }
        return new StructureBlocks(size, Palette, result);
    }

    /// <summary>
    /// Dónde acaba la columna (x, z) de una estructura de <paramref name="sx"/> × <paramref name="sz"/> al cargarla con
    /// ese giro y espejo (el espejo antes del giro; giro horario visto desde arriba: el norte pasa al este).
    /// </summary>
    public static (int X, int Z) TransformCell(int sx, int sz, int x, int z, int rotation, string mirror)
    {
        var mx = mirror is "x" or "xz" ? sx - 1 - x : x;
        var mz = mirror is "z" or "xz" ? sz - 1 - z : z;
        return rotation switch
        {
            90 => (sz - 1 - mz, mx),
            180 => (sx - 1 - mx, sz - 1 - mz),
            270 => (mz, sx - 1 - mx),
            _ => (mx, mz),
        };
    }

    /// <summary>Lee los bloques; null si no es una estructura o es demasiado grande para dibujarla.</summary>
    public static StructureBlocks? TryRead(ReadOnlySpan<byte> data)
    {
        if (StructureFile.TryReadSize(data) is not { } size || (long)size.X * size.Y * size.Z > MaxVolume)
        {
            return null;
        }
        Dictionary<string, object?> root;
        try
        {
            root = NbtReader.ReadRoot(data);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        var volume = size.X * size.Y * size.Z;
        var indices = new int[volume];
        Array.Fill(indices, -1);
        if (root.GetValueOrDefault("structure") is not Dictionary<string, object?> structure)
        {
            return null;
        }
        var palette = new List<string>();
        if (structure.GetValueOrDefault("palette") is Dictionary<string, object?> palettes &&
            palettes.GetValueOrDefault("default") is Dictionary<string, object?> def &&
            def.GetValueOrDefault("block_palette") is List<object?> blocks)
        {
            foreach (var block in blocks)
            {
                var name = block is Dictionary<string, object?> b && b.GetValueOrDefault("name") is string n ? n : "air";
                palette.Add(name.StartsWith("minecraft:", StringComparison.Ordinal) ? name["minecraft:".Length..] : name);
            }
        }
        if (structure.GetValueOrDefault("block_indices") is List<object?> layers)
        {
            // Capa 0: el bloque; capa 1: lo que lo acompaña (normalmente agua). La 0 manda; la 1 rellena donde la 0 está vacía.
            for (var layer = layers.Count - 1; layer >= 0; layer--)
            {
                if (NbtReader.AsIntList(layers[layer]) is not { } values)
                {
                    continue;
                }
                var n = Math.Min(values.Length, volume);
                for (var i = 0; i < n; i++)
                {
                    var v = values[i];
                    if (v >= 0 && v < palette.Count && !BlockColors.IsEmpty(palette[v]))
                    {
                        indices[i] = v;
                    }
                }
            }
        }
        return new StructureBlocks(size, palette, indices);
    }
}
