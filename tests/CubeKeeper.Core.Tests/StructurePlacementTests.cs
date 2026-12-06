using System.Text;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

public class StructurePlacementTests
{
    private const string Reply = """Target data: [{"dimension":0,"position":{"x":10.5,"y":65.62,"z":-3.3},"uniqueId":"-12884901887","yRot":-90.0}]""";

    [Fact]
    public void Reads_querytarget_and_finds_the_feet()
    {
        var p = StructurePlacement.ParseQueryTarget(Reply)!;
        Assert.Equal("overworld", p.DimensionName);
        Assert.Equal(Facing.East, p.Facing);
        Assert.Equal((10, 64, -4), p.Feet);

        Assert.Equal((0, 64, 0), new PlayerPosition(0, 0.2, 64.0, 0.9, 0).Feet); // sin la altura de los ojos
        Assert.Equal((0, 64, 0), new PlayerPosition(0, 0.2, 66.12, 0.9, 0).Feet); // de pie en una losa (64,5)
        Assert.Equal("nether", new PlayerPosition(1, 0, 0, 0, 0).DimensionName);
    }

    [Theory]
    [InlineData("No targets matched selector")]
    [InlineData("Target data: []")]
    [InlineData("Target data: [{\"dimension\":0}]")]
    [InlineData("Target data: [no es json]")]
    public void Ignores_other_replies(string line) => Assert.Null(StructurePlacement.ParseQueryTarget(line));

    [Theory]
    [InlineData(0, Facing.South)]
    [InlineData(30, Facing.South)]
    [InlineData(-30, Facing.South)]
    [InlineData(90, Facing.West)]
    [InlineData(180, Facing.North)]
    [InlineData(-180, Facing.North)]
    [InlineData(-90, Facing.East)]
    [InlineData(270, Facing.East)]
    [InlineData(-450, Facing.East)]
    public void Turns_the_yaw_into_a_direction(double yaw, Facing expected) => Assert.Equal(expected, StructurePlacement.FacingFromYaw(yaw));

    [Theory]
    // Pies en (0, 64, 0); estructura de 3 (X) × 2 (Y) × 5 (Z).
    [InlineData(0.0, 0, -1, 64, 1, 3, 5)]    // al sur: empieza en z=1, centrada en x
    [InlineData(-90.0, 0, 1, 64, -2, 3, 5)]  // al este: empieza en x=1, centrada en z
    [InlineData(180.0, 0, -1, 64, -5, 3, 5)] // al norte: acaba en z=-1
    [InlineData(90.0, 0, -3, 64, -2, 3, 5)]  // al oeste: acaba en x=-1
    [InlineData(0.0, 90, -2, 64, 1, 5, 3)]   // girada 90°: X y Z se cambian
    public void Places_the_structure_in_front_and_away_from_the_player(double yaw, int rotation, int x, int y, int z, int sx, int sz)
    {
        var box = StructurePlacement.PlaceInFront(new PlayerPosition(0, 0.5, 65.62, 0.5, yaw), new StructureSize(3, 2, 5), rotation);
        Assert.Equal(new BlockBox(x, y, z, sx, 2, sz), box);
        // Nunca incluye la casilla del jugador.
        Assert.False(box.X <= 0 && 0 <= box.MaxX && box.Z <= 0 && 0 <= box.MaxZ);
    }

    [Fact]
    public void The_helper_outline_starts_behind_the_block()
    {
        var size = new StructureSize(3, 2, 5);
        Assert.Equal((-1, 0, 1), StructurePlacement.HelperOffset(Facing.South, size));
        Assert.Equal((1, 0, -2), StructurePlacement.HelperOffset(Facing.East, size));
        Assert.Equal((-1, 0, -5), StructurePlacement.HelperOffset(Facing.North, size));
        Assert.Equal((-3, 0, -2), StructurePlacement.HelperOffset(Facing.West, size));
        // El contorno del bloque es la caja de «Colocar» (sin girar) una casilla más allá: el bloque ocupa la de delante.
        foreach (var (yaw, facing) in new[] { (0.0, Facing.South), (-90.0, Facing.East), (180.0, Facing.North), (90.0, Facing.West) })
        {
            var player = new PlayerPosition(0, 0.5, 65.62, 0.5, yaw);
            var block = StructurePlacement.InFront(player.Feet, facing);
            var offset = StructurePlacement.HelperOffset(facing, size);
            var box = StructurePlacement.PlaceInFront(player, size, 0);
            var ahead = StructurePlacement.InFront((box.X, box.Y, box.Z), facing);
            Assert.Equal(ahead, (block.X + offset.X, block.Y + offset.Y, block.Z + offset.Z));
        }
    }

    [Fact]
    public void The_helper_is_a_one_block_structure_with_the_settings_inside()
    {
        var bytes = StructurePlacement.StructureBlockHelper("cubekeeper:granja", new StructureSize(3, 2, 5), (0, 0, 1));
        Assert.Equal(new StructureSize(1, 1, 1), StructureFile.TryReadSize(bytes));
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("minecraft:structure_block", text);
        Assert.Contains("cubekeeper:granja", text);
        Assert.Contains("showBoundingBox", text);
    }

    [Fact]
    public void The_box_between_two_corners_includes_both()
    {
        Assert.Equal(new BlockBox(-2, 64, 3, 5, 4, 7), StructurePlacement.Between((2, 67, 3), (-2, 64, 9)));
        Assert.Equal(new BlockBox(0, 64, 0, 1, 10, 1), StructurePlacement.Between((0, 64, 0), (0, 64, 0), height: 10));
        Assert.Null(StructurePlacement.ValidateSaveBox(new BlockBox(0, 0, 0, 64, 384, 64)));
        Assert.Contains("demasiado grande", StructurePlacement.ValidateSaveBox(new BlockBox(0, 0, 0, 65, 1, 1)));
        Assert.Contains("vacía", StructurePlacement.ValidateSaveBox(new BlockBox(0, 0, 0, 1, 0, 1)));
    }
}
