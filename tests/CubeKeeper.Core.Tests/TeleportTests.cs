using CubeKeeper.Core.Game;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

public class TeleportTests
{
    [Fact]
    public void Builds_the_commands()
    {
        Assert.Equal("execute in nether run tp @a[name=\"Papa Oso\"] 10 70 -5 true", Teleport.ToPoint("Papa Oso", 1, 10, 70, -5));
        Assert.Equal(
            ["execute in overworld run tp @a[name=\"Peque\"] 100 320 -200", "execute in overworld run spreadplayers 100 -200 0 1 @a[name=\"Peque\"]"],
            Teleport.ToSurface("Peque", 100, -200));
        Assert.Equal("tp @a[name=\"Peque\"] @a[name=\"Papa\"]", Teleport.ToPlayer("Peque", "Papa"));
    }

    [Fact]
    public void A_waypoint_from_a_position_uses_the_feet()
    {
        var w = Teleport.FromPosition("  Casa ", new PlayerPosition(1, 10.5, 65.62, -3.3, 0));
        Assert.Equal(new Waypoint("Casa", 1, 10, 64, -4), w);
        Assert.Equal("nether", w.DimensionName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Pa\"pa")]
    [InlineData("Pa\npa")]
    public void Rejects_unsafe_player_names(string? name) => Assert.NotNull(Teleport.ValidatePlayer(name));

    [Fact]
    public void Validates_names_and_coordinates()
    {
        Assert.Null(Teleport.ValidatePlayer("Alucard#9583"));
        Assert.Null(Teleport.ValidateWaypointName("Casa de la abuela"));
        Assert.NotNull(Teleport.ValidateWaypointName(" "));
        Assert.NotNull(Teleport.ValidateWaypointName(new string('a', 41)));
        Assert.Null(Teleport.ValidateCoordinates(-1000, null, 2000));
        Assert.NotNull(Teleport.ValidateCoordinates(0, 400, 0));
        Assert.NotNull(Teleport.ValidateCoordinates(40_000_000, 64, 0));
    }
}
