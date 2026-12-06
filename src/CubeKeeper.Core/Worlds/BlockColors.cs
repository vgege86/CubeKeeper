namespace CubeKeeper.Core.Worlds;

/// <summary>Color RGBA de un bloque para las vistas previas.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public bool IsOpaque => A == 255;

    public Rgba Shade(double factor) =>
        new((byte)Math.Clamp(R * factor, 0, 255), (byte)Math.Clamp(G * factor, 0, 255), (byte)Math.Clamp(B * factor, 0, 255), A);
}

/// <summary>
/// Color aproximado de cada bloque por su nombre (sin texturas: solo para reconocer la construcción de un vistazo).
/// Los bloques que no conoce reciben un color apagado fijo sacado del nombre.
/// </summary>
public static class BlockColors
{
    private static readonly (string Name, Rgba Color)[] Dyes =
    [
        ("light_blue", new(58, 175, 217)), ("light_gray", new(142, 142, 134)), ("silver", new(142, 142, 134)),
        ("white", new(233, 236, 236)), ("orange", new(240, 118, 19)), ("magenta", new(189, 68, 179)),
        ("yellow", new(248, 197, 39)), ("lime", new(112, 185, 25)), ("pink", new(237, 141, 172)),
        ("gray", new(62, 68, 71)), ("cyan", new(21, 137, 145)), ("purple", new(121, 42, 172)),
        ("blue", new(53, 57, 157)), ("brown", new(114, 71, 40)), ("green", new(84, 109, 27)),
        ("red", new(161, 39, 34)), ("black", new(20, 21, 25)),
    ];

    private static readonly (string Name, Rgba Color)[] Woods =
    [
        ("dark_oak", new(66, 43, 20)), ("pale_oak", new(228, 217, 213)), ("oak", new(162, 130, 78)),
        ("spruce", new(114, 84, 48)), ("birch", new(196, 179, 123)), ("jungle", new(160, 115, 80)),
        ("acacia", new(168, 90, 50)), ("mangrove", new(117, 54, 48)), ("cherry", new(226, 178, 172)),
        ("bamboo", new(193, 173, 80)), ("crimson", new(101, 48, 70)), ("warped", new(43, 104, 99)),
    ];

    private static readonly string[] DyedThings =
        ["wool", "carpet", "concrete", "terracotta", "glass", "shulker", "bed", "candle", "banner"];

    private static readonly string[] WoodThings =
        ["planks", "log", "wood", "stem", "hyphae", "fence", "door", "stairs", "slab", "sign", "button", "pressure_plate", "trapdoor", "shelf"];

    /// <summary>Por orden: gana el primero cuyo texto aparece en el nombre.</summary>
    private static readonly (string Key, Rgba Color)[] Keywords =
    [
        ("water", new(63, 118, 228, 170)), ("lava", new(207, 92, 15)), ("packed_ice", new(141, 180, 250)),
        ("blue_ice", new(116, 167, 253)), ("ice", new(145, 183, 253, 200)), ("powder_snow", new(248, 253, 253)),
        ("snow", new(240, 250, 250)), ("glass", new(200, 225, 235, 90)), ("leaves", new(60, 120, 40)),
        ("azalea", new(90, 130, 50)), ("grass_block", new(95, 159, 53)), ("grass_path", new(148, 122, 65)),
        ("dirt_path", new(148, 122, 65)), ("short_grass", new(90, 150, 50)), ("tall_grass", new(90, 150, 50)),
        ("tallgrass", new(90, 150, 50)), ("fern", new(80, 130, 45)), ("vine", new(60, 110, 30)),
        ("sapling", new(70, 130, 40)), ("bookshelf", new(117, 94, 59)), ("crafting_table", new(120, 90, 60)),
        ("chest", new(160, 115, 50)), ("barrel", new(134, 100, 58)), ("furnace", new(110, 110, 110)),
        ("smoker", new(100, 95, 90)), ("glowstone", new(250, 210, 120)), ("sea_lantern", new(172, 199, 190)),
        ("lantern", new(250, 200, 110)), ("torch", new(250, 210, 120)), ("froglight", new(240, 230, 170)),
        ("shroomlight", new(240, 146, 70)), ("redstone_block", new(175, 24, 5)), ("redstone", new(160, 30, 10)), ("bedrock", new(85, 85, 85)),
        ("deepslate", new(80, 80, 85)), ("cobblestone", new(122, 122, 122)),
        ("mossy", new(105, 120, 90)), ("polished_andesite", new(132, 135, 134)), ("andesite", new(136, 136, 136)),
        ("diorite", new(188, 188, 188)), ("granite", new(149, 103, 85)), ("blackstone", new(42, 36, 41)),
        ("basalt", new(80, 80, 85)), ("tuff", new(108, 109, 102)), ("calcite", new(223, 224, 220)),
        ("nether_brick", new(44, 21, 26)), ("netherrack", new(97, 38, 38)), ("nether_wart_block", new(114, 3, 2)),
        ("soul_sand", new(81, 62, 50)), ("soul_soil", new(75, 57, 46)), ("end_stone", new(219, 222, 158)),
        ("purpur", new(169, 125, 169)), ("prismarine", new(99, 156, 151)), ("quartz", new(235, 229, 222)),
        ("crying_obsidian", new(32, 10, 60)), ("obsidian", new(15, 10, 24)), ("red_sandstone", new(181, 98, 31)),
        ("sandstone", new(216, 203, 155)), ("red_sand", new(190, 102, 33)), ("sand", new(219, 207, 163)),
        ("gravel", new(131, 127, 126)), ("clay", new(160, 166, 179)), ("mud_brick", new(137, 103, 79)),
        ("mud", new(60, 57, 60)), ("podzol", new(91, 63, 24)), ("mycelium", new(111, 99, 105)),
        ("moss", new(89, 109, 45)), ("farmland", new(110, 75, 45)), ("dirt", new(134, 96, 67)),
        ("stone_brick", new(122, 121, 122)), ("stonebrick", new(122, 121, 122)), ("brick", new(150, 74, 58)),
        ("smooth_stone", new(158, 158, 158)), ("stone", new(125, 125, 125)), ("terracotta", new(152, 94, 67)),
        ("hardened_clay", new(152, 94, 67)), ("iron", new(220, 220, 220)), ("gold", new(246, 208, 61)),
        ("diamond", new(98, 237, 228)), ("emerald", new(42, 203, 87)), ("lapis", new(31, 67, 140)),
        ("copper", new(192, 107, 79)),
        ("coal", new(20, 20, 20)), ("amethyst", new(133, 97, 191)), ("hay", new(166, 136, 38)),
        ("pumpkin", new(198, 118, 24)), ("melon", new(111, 145, 30)), ("cactus", new(85, 127, 43)),
        ("sponge", new(195, 192, 74)), ("tnt", new(219, 68, 52)), ("rail", new(130, 110, 90)),
        ("bone_block", new(229, 225, 207)), ("honey", new(251, 185, 52)), ("slime", new(111, 192, 91, 200)),
        ("rose", new(200, 40, 40)), ("poppy", new(200, 40, 40)), ("tulip", new(220, 90, 90)),
        ("dandelion", new(240, 220, 50)), ("flower", new(220, 120, 160)), ("wheat", new(200, 180, 80)),
        ("carrots", new(230, 140, 30)), ("potatoes", new(190, 170, 90)), ("kelp", new(80, 140, 50)),
        ("seagrass", new(60, 120, 50)), ("coral", new(220, 90, 120)), ("cobweb", new(225, 225, 225, 120)),
        ("web", new(225, 225, 225, 120)), ("chain", new(60, 65, 75)), ("bars", new(140, 140, 140, 160)),
        ("anvil", new(70, 70, 70)), ("bell", new(230, 190, 60)), ("beacon", new(120, 220, 210)),
        ("command_block", new(180, 130, 90)), ("structure_block", new(90, 75, 90)), ("jigsaw", new(90, 75, 90)),
    ];

    /// <summary>Bloques que no se ven (aire, vacío de estructura, luz, barrera…).</summary>
    public static bool IsEmpty(string name) =>
        name is "air" or "cave_air" or "void_air" or "structure_void" or "barrier" or "border_block" or "allow" or "deny" ||
        name.StartsWith("light_block", StringComparison.Ordinal);

    /// <summary>Color del bloque; null si no se ve.</summary>
    public static Rgba? For(string name)
    {
        if (IsEmpty(name))
        {
            return null;
        }
        if (DyedThings.Any(name.Contains) && Dyes.FirstOrDefault(d => name.Contains(d.Name, StringComparison.Ordinal)) is { Name: not null } dye)
        {
            return name.Contains("glass", StringComparison.Ordinal) ? dye.Color with { A = 130 } : dye.Color;
        }
        if (WoodThings.Any(name.Contains) && Woods.FirstOrDefault(w => name.Contains(w.Name, StringComparison.Ordinal)) is { Name: not null } wood)
        {
            var isTrunk = name.Contains("log", StringComparison.Ordinal) || name.EndsWith("_wood", StringComparison.Ordinal) ||
                name.Contains("stem", StringComparison.Ordinal) || name.Contains("hyphae", StringComparison.Ordinal);
            return isTrunk ? wood.Color.Shade(0.75) : wood.Color;
        }
        foreach (var (key, color) in Keywords)
        {
            if (name.Contains(key, StringComparison.Ordinal))
            {
                return color;
            }
        }
        if (WoodThings.Any(name.Contains))
        {
            return Woods[2].Color; // "planks", "fence"… sin tipo de madera (versiones antiguas): roble.
        }
        return Fallback(name);
    }

    /// <summary>Color apagado y siempre igual para un nombre desconocido.</summary>
    private static Rgba Fallback(string name)
    {
        var hash = 2166136261u;
        foreach (var c in name)
        {
            hash = (hash ^ c) * 16777619u;
        }
        var hue = hash % 360 / 60.0;
        const double chroma = 70, low = 100;
        var x = chroma * (1 - Math.Abs(hue % 2 - 1));
        var (r, g, b) = (int)hue switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        return new Rgba((byte)(low + r), (byte)(low + g), (byte)(low + b));
    }
}
