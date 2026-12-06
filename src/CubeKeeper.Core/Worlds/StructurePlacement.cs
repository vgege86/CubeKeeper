using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CubeKeeper.Core.Worlds;

/// <summary>Hacia dónde mira el jugador (en ejes del mundo).</summary>
public enum Facing
{
    /// <summary>+Z</summary>
    South,
    /// <summary>-X</summary>
    West,
    /// <summary>-Z</summary>
    North,
    /// <summary>+X</summary>
    East,
}

/// <summary>Posición de un jugador según <c>querytarget</c>.</summary>
public sealed record PlayerPosition(int Dimension, double X, double Y, double Z, double YRot)
{
    /// <summary>Nombre de la dimensión para <c>execute in</c>.</summary>
    public string DimensionName => Dimension switch { 1 => "nether", 2 => "the_end", _ => "overworld" };

    public Facing Facing => StructurePlacement.FacingFromYaw(YRot);

    /// <summary>
    /// Bloque en el que están los pies. En Bedrock, la posición de un jugador va a la altura de los ojos (1,62 por
    /// encima de los pies): se nota en la parte decimal (x,62 en un bloque entero, x,12 en una losa). Si no la lleva,
    /// se toma tal cual.
    /// </summary>
    public (int X, int Y, int Z) Feet
    {
        get
        {
            var frac = Y - Math.Floor(Y);
            var eyes = Math.Abs(frac - 0.62) < 0.02 || Math.Abs(frac - 0.12) < 0.02;
            return ((int)Math.Floor(X), (int)Math.Floor((eyes ? Y - 1.62 : Y) + 0.001), (int)Math.Floor(Z));
        }
    }
}

/// <summary>Una caja de bloques (esquina mínima y medidas).</summary>
public sealed record BlockBox(int X, int Y, int Z, int SizeX, int SizeY, int SizeZ)
{
    public int MaxX => X + SizeX - 1;
    public int MaxY => Y + SizeY - 1;
    public int MaxZ => Z + SizeZ - 1;
}

/// <summary>
/// Cálculos para colocar una estructura delante de un jugador desde la consola del servidor (sin trucos ni creativo) y
/// para el bloque de estructuras ya configurado que se pone a su lado.
/// </summary>
public static class StructurePlacement
{
    /// <summary>Lo más grande que deja guardar Bedrock de una vez.</summary>
    public static readonly (int X, int Y, int Z) MaxSaveSize = (64, 384, 64);

    /// <summary>Caja entre dos esquinas (incluidas), con un alto opcional desde la más baja.</summary>
    public static BlockBox Between((int X, int Y, int Z) a, (int X, int Y, int Z) b, int? height = null)
    {
        var y = Math.Min(a.Y, b.Y);
        var sy = height ?? Math.Abs(a.Y - b.Y) + 1;
        return new BlockBox(Math.Min(a.X, b.X), y, Math.Min(a.Z, b.Z), Math.Abs(a.X - b.X) + 1, sy, Math.Abs(a.Z - b.Z) + 1);
    }

    /// <summary>Mensaje si la caja no se puede guardar (demasiado grande o vacía); null si vale.</summary>
    public static string? ValidateSaveBox(BlockBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        if (box.SizeX < 1 || box.SizeY < 1 || box.SizeZ < 1)
        {
            return "La caja está vacía.";
        }
        return box.SizeX > MaxSaveSize.X || box.SizeY > MaxSaveSize.Y || box.SizeZ > MaxSaveSize.Z
            ? $"Es demasiado grande: como mucho {MaxSaveSize.X} × {MaxSaveSize.Y} × {MaxSaveSize.Z} bloques (ancho × alto × fondo)."
            : null;
    }

    /// <summary>Giros válidos de <c>structure load</c>.</summary>
    public static readonly int[] Rotations = [0, 90, 180, 270];

    /// <summary>Espejos válidos de <c>structure load</c>.</summary>
    public static readonly string[] Mirrors = ["none", "x", "z", "xz"];

    /// <summary>Lee la respuesta de <c>querytarget</c> («Target data: [{…}]»); null si no hay jugador.</summary>
    public static PlayerPosition? ParseQueryTarget(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var start = line.IndexOf('[', StringComparison.Ordinal);
        var end = line.LastIndexOf(']');
        if (!line.Contains("Target data", StringComparison.OrdinalIgnoreCase) || start < 0 || end <= start)
        {
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(line[start..(end + 1)]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return null;
            }
            var t = doc.RootElement[0];
            var pos = t.GetProperty("position");
            return new PlayerPosition(
                t.TryGetProperty("dimension", out var d) && d.TryGetInt32(out var dim) ? dim : 0,
                pos.GetProperty("x").GetDouble(),
                pos.GetProperty("y").GetDouble(),
                pos.GetProperty("z").GetDouble(),
                t.TryGetProperty("yRot", out var r) && r.TryGetDouble(out var yaw) ? yaw : 0);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Bedrock: 0° mira al sur (+Z), 90° al oeste (-X), ±180° al norte (-Z), -90° al este (+X).</summary>
    public static Facing FacingFromYaw(double yaw)
    {
        var a = ((yaw % 360) + 360) % 360;
        return a switch
        {
            >= 45 and < 135 => Facing.West,
            >= 135 and < 225 => Facing.North,
            >= 225 and < 315 => Facing.East,
            _ => Facing.South,
        };
    }

    /// <summary>Medidas después de girar (90° y 270° cambian X por Z).</summary>
    public static (int X, int Y, int Z) Rotated(StructureSize size, int rotation)
    {
        ArgumentNullException.ThrowIfNull(size);
        return rotation is 90 or 270 ? (size.Z, size.Y, size.X) : (size.X, size.Y, size.Z);
    }

    /// <summary>Casilla delante de los pies del jugador.</summary>
    public static (int X, int Y, int Z) InFront((int X, int Y, int Z) feet, Facing facing) => facing switch
    {
        Facing.South => (feet.X, feet.Y, feet.Z + 1),
        Facing.North => (feet.X, feet.Y, feet.Z - 1),
        Facing.East => (feet.X + 1, feet.Y, feet.Z),
        _ => (feet.X - 1, feet.Y, feet.Z),
    };

    /// <summary>
    /// Dónde queda la estructura colocada delante del jugador: empieza en la casilla de delante, a la altura de los pies,
    /// centrada a lo ancho, y se aleja de él (así nunca queda dentro).
    /// </summary>
    public static BlockBox PlaceInFront(PlayerPosition player, StructureSize size, int rotation)
    {
        ArgumentNullException.ThrowIfNull(player);
        var (sx, sy, sz) = Rotated(size, rotation);
        var feet = player.Feet;
        var (fx, fy, fz) = InFront(feet, player.Facing);
        return player.Facing switch
        {
            Facing.South => new BlockBox(fx - sx / 2, fy, fz, sx, sy, sz),
            Facing.East => new BlockBox(fx, fy, fz - sz / 2, sx, sy, sz),
            Facing.North => new BlockBox(fx - sx / 2, fy, fz - sz + 1, sx, sy, sz),
            _ => new BlockBox(fx - sx + 1, fy, fz - sz / 2, sx, sy, sz),
        };
    }

    /// <summary>
    /// Desplazamiento del bloque de estructuras (puesto delante del jugador) para que el contorno empiece justo detrás
    /// de él, centrado a lo ancho y alejándose del jugador (como <see cref="PlaceInFront"/> sin girar).
    /// </summary>
    public static (int X, int Y, int Z) HelperOffset(Facing facing, StructureSize size)
    {
        ArgumentNullException.ThrowIfNull(size);
        return facing switch
        {
            Facing.South => (-(size.X / 2), 0, 1),
            Facing.East => (1, 0, -(size.Z / 2)),
            Facing.North => (-(size.X / 2), 0, -size.Z),
            _ => (-size.X, 0, -(size.Z / 2)),
        };
    }

    /// <summary>Sufijo del bloque preparado para cada orientación.</summary>
    public static string HelperSuffix(Facing facing) => facing switch
    {
        Facing.South => "s",
        Facing.North => "n",
        Facing.East => "e",
        _ => "o",
    };

    public static string Coordinates(int x, int y, int z) =>
        string.Create(CultureInfo.InvariantCulture, $"{x} {y} {z}");

    /// <summary>
    /// Un .mcstructure de un solo bloque: un bloque de estructuras en modo Cargar con el nombre, el tamaño y el
    /// desplazamiento ya puestos y el contorno a la vista.
    /// </summary>
    public static byte[] StructureBlockHelper(string structureName, StructureSize size, (int X, int Y, int Z) offset)
    {
        ArgumentNullException.ThrowIfNull(structureName);
        ArgumentNullException.ThrowIfNull(size);
        var w = new NbtWriter();
        w.BeginCompound(null);
        w.Int("format_version", 1);
        w.IntList("size", [1, 1, 1]);
        w.BeginCompound("structure");
        w.BeginList("block_indices", NbtWriter.ListTag, 2);
        w.IntListItem([0]);
        w.IntListItem([-1]);
        w.BeginList("entities", NbtWriter.CompoundTag, 0);
        w.BeginCompound("palette");
        w.BeginCompound("default");
        w.BeginList("block_palette", NbtWriter.CompoundTag, 1);
        w.BeginCompound(null, listItem: true);
        w.String("name", "minecraft:structure_block");
        w.BeginCompound("states");
        w.String("structure_block_type", "load");
        w.End();
        w.Int("version", 18100737);
        w.End();
        w.BeginCompound("block_position_data");
        w.BeginCompound("0");
        w.BeginCompound("block_entity_data");
        w.String("id", "StructureBlock");
        w.Byte("isMovable", 1);
        w.Int("x", 0);
        w.Int("y", 0);
        w.Int("z", 0);
        w.Int("data", 2); // 2 = Cargar
        w.String("structureName", structureName);
        w.String("dataField", string.Empty);
        w.Int("xStructureOffset", offset.X);
        w.Int("yStructureOffset", offset.Y);
        w.Int("zStructureOffset", offset.Z);
        w.Int("xStructureSize", size.X);
        w.Int("yStructureSize", size.Y);
        w.Int("zStructureSize", size.Z);
        w.Byte("ignoreEntities", 0);
        w.Byte("includePlayers", 0);
        w.Byte("removeBlocks", 0);
        w.Byte("showBoundingBox", 1);
        w.Byte("rotation", 0);
        w.Byte("mirror", 0);
        w.Int("redstoneSaveMode", 0);
        w.Float("integrity", 100f);
        w.Long("seed", 0);
        w.Byte("animationMode", 0);
        w.Float("animationSeconds", 0f);
        w.Byte("isPowered", 0);
        w.End();
        w.End();
        w.End();
        w.End();
        w.End();
        w.End();
        w.IntList("structure_world_origin", [0, 0, 0]);
        w.End();
        return w.ToArray();
    }

    /// <summary>Escritor mínimo de NBT little-endian (el de Bedrock).</summary>
    private sealed class NbtWriter
    {
        public const byte CompoundTag = 10;
        public const byte ListTag = 9;
        private readonly MemoryStream _ms = new();

        public byte[] ToArray() => _ms.ToArray();

        public void BeginCompound(string? name, bool listItem = false)
        {
            if (!listItem)
            {
                Tag(10, name ?? string.Empty);
            }
        }

        public void End() => _ms.WriteByte(0);

        public void BeginList(string name, byte itemType, int count)
        {
            Tag(9, name);
            _ms.WriteByte(itemType);
            WriteInt(count);
        }

        public void IntListItem(int[] values)
        {
            _ms.WriteByte(3);
            WriteInt(values.Length);
            foreach (var v in values)
            {
                WriteInt(v);
            }
        }

        public void IntList(string name, int[] values)
        {
            Tag(9, name);
            IntListItem(values);
        }

        public void Byte(string name, byte value)
        {
            Tag(1, name);
            _ms.WriteByte(value);
        }

        public void Int(string name, int value)
        {
            Tag(3, name);
            WriteInt(value);
        }

        public void Long(string name, long value)
        {
            Tag(4, name);
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(b, value);
            _ms.Write(b);
        }

        public void Float(string name, float value)
        {
            Tag(5, name);
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteSingleLittleEndian(b, value);
            _ms.Write(b);
        }

        public void String(string name, string value)
        {
            Tag(8, name);
            WriteString(value);
        }

        private void Tag(byte type, string name)
        {
            _ms.WriteByte(type);
            WriteString(name);
        }

        private void WriteInt(int value)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(b, value);
            _ms.Write(b);
        }

        private void WriteString(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Span<byte> l = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(l, (ushort)bytes.Length);
            _ms.Write(l);
            _ms.Write(bytes);
        }
    }
}
