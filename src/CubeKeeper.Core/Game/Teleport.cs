using System.Globalization;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Game;

/// <summary>Un sitio guardado del mundo («casa», «granja»…) al que se puede llevar a un jugador.</summary>
public sealed record Waypoint(string Name, int Dimension, int X, int Y, int Z)
{
    public const int MaxNameLength = 40;

    public string DimensionName => Teleport.DimensionName(Dimension);
}

/// <summary>
/// Órdenes de consola para llevar a un jugador a un sitio. Se mandan desde la consola del servidor, que no necesita
/// trucos. Se apunta al jugador con <c>@a[name="…"]</c> (vale aunque el nombre tenga espacios).
/// </summary>
public static class Teleport
{
    /// <summary>Altura desde la que se busca el suelo (por encima de cualquier construcción).</summary>
    public const int SurfaceSearchY = 320;

    public static readonly IReadOnlyList<(int Id, string Name, string Label)> Dimensions =
    [
        (0, "overworld", "Superficie"),
        (1, "nether", "Nether"),
        (2, "the_end", "End"),
    ];

    public static string DimensionName(int id) => id switch { 1 => "nether", 2 => "the_end", _ => "overworld" };

    public static string DimensionLabel(int id) => id switch { 1 => "Nether", 2 => "End", _ => "Superficie" };

    /// <summary>Mensaje si el nombre del jugador no se puede usar en una orden; null si vale.</summary>
    public static string? ValidatePlayer(string? player) =>
        string.IsNullOrWhiteSpace(player) || player.Contains('"', StringComparison.Ordinal) || player.Any(char.IsControl)
            ? "Jugador no válido."
            : null;

    /// <summary>Mensaje si el nombre del sitio no vale; null si vale.</summary>
    public static string? ValidateWaypointName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Escribe un nombre.";
        }
        if (name.Trim().Length > Waypoint.MaxNameLength)
        {
            return $"Como mucho {Waypoint.MaxNameLength} caracteres.";
        }
        return name.Any(char.IsControl) ? "El nombre no puede tener saltos de línea." : null;
    }

    /// <summary>Mensaje si las coordenadas están fuera del mundo; null si valen.</summary>
    public static string? ValidateCoordinates(int x, int? y, int z)
    {
        const int limit = 30_000_000;
        if (Math.Abs(x) > limit || Math.Abs(z) > limit)
        {
            return "Coordenadas fuera del mundo.";
        }
        return y is < -64 or > 320 ? "La altura tiene que estar entre -64 y 320." : null;
    }

    /// <summary>
    /// A un punto exacto. Con <c>checkForBlocks</c> el juego no le mueve si el sitio está ocupado por bloques (así nadie
    /// acaba dentro de una pared).
    /// </summary>
    public static string ToPoint(string player, int dimension, int x, int y, int z) =>
        string.Create(CultureInfo.InvariantCulture,
            $"execute in {DimensionName(dimension)} run tp {Target(player)} {x} {y} {z} true");

    /// <summary>A todos los jugadores conectados a la vez.</summary>
    public static string AllToPoint(int dimension, int x, int y, int z) =>
        string.Create(CultureInfo.InvariantCulture,
            $"execute in {DimensionName(dimension)} run tp @a {x} {y} {z} true");

    /// <summary>
    /// Al suelo en esa X y Z (sin saber la altura): primero arriba del todo y luego <c>spreadplayers</c>, que le deja
    /// encima del bloque más alto. Solo en la superficie: en el Nether le dejaría encima del techo.
    /// </summary>
    public static IReadOnlyList<string> ToSurface(string player, int x, int z) =>
    [
        string.Create(CultureInfo.InvariantCulture, $"execute in overworld run tp {Target(player)} {x} {SurfaceSearchY} {z}"),
        string.Create(CultureInfo.InvariantCulture, $"execute in overworld run spreadplayers {x} {z} 0 1 {Target(player)}"),
    ];

    /// <summary>Junto a otro jugador (aunque esté en otra dimensión).</summary>
    public static string ToPlayer(string player, string target) => $"tp {Target(player)} {Target(target)}";

    /// <summary>Sitio guardado a partir de dónde está un jugador ahora (sus pies).</summary>
    public static Waypoint FromPosition(string name, PlayerPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        var (x, y, z) = position.Feet;
        return new Waypoint(name.Trim(), position.Dimension, x, y, z);
    }

    public static string Target(string player) => $"@a[name=\"{player}\"]";
}
