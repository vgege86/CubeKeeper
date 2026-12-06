using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.Worlds;
using Microsoft.Extensions.Logging.Abstractions;

namespace CubeKeeper.Infrastructure.Tests;

public class StructurePlacerTests
{
    internal sealed class Presence(params string[] names) : IPlayerPresence
    {
        public IReadOnlyList<CubeKeeper.Core.Players.OnlinePlayer> Online { get; set; } =
            names.Select(n => new CubeKeeper.Core.Players.OnlinePlayer(n, null, DateTimeOffset.UtcNow)).ToList();

        public event Action? Changed { add { } remove { } }

        public Task ResyncAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static StructurePlacer Create(SupervisorFixture f)
    {
        var runner = new ConsoleCommandRunner(f.Supervisor, f.Console);
        return new StructurePlacer(f.Supervisor, runner, new CubeKeeper.Infrastructure.Players.PlayerPositionService(f.Supervisor, runner, new Presence()),
            NullLogger<StructurePlacer>.Instance);
    }

    internal static IReadOnlyList<string> Commands(SupervisorFixture f) =>
        f.Console.Snapshot().Where(l => l.Kind == ConsoleLineKind.Command).Select(l => l.Text.TrimStart('>', ' ')).ToList();

    [Fact]
    public async Task Places_in_front_of_the_player_saving_the_area_first_and_undoes_it()
    {
        await using var f = new SupervisorFixture();
        var placer = Create(f);
        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);
        await f.Supervisor.SendCommandAsync("join Papa 2535400000000001");

        Assert.Null(placer.LastPlacement);
        var record = await placer.PlaceAsync("cubekeeper:granja", new StructureSize(3, 2, 5), "Papa", 90, "x");

        // El falso mira al este (yRot -90) con los pies en (10, 64, -4): empieza en x=11, centrada en z; girada, X y Z se cambian.
        Assert.Equal(new BlockBox(11, 64, -5, 5, 2, 3), record.Box);
        var commands = Commands(f);
        Assert.DoesNotContain(commands, c => c.StartsWith("querytarget", StringComparison.Ordinal)); // no se guardan en la Consola
        var save = commands.ToList().FindIndex(c => c == "execute in overworld run structure save cubekeeper_deshacer 11 64 -5 15 65 -3 false memory true");
        var load = commands.ToList().FindIndex(c => c == "execute in overworld run structure load cubekeeper:granja 11 64 -5 90_degrees x");
        Assert.True(save >= 0 && load > save, string.Join(" | ", commands));
        Assert.Equal(record, placer.LastPlacement);

        await placer.UndoAsync();
        Assert.Contains("execute in overworld run structure load cubekeeper_deshacer 11 64 -5", Commands(f));
        Assert.Null(placer.LastPlacement);
        await Assert.ThrowsAsync<InvalidOperationException>(() => placer.UndoAsync());

        await placer.GiveStructureBlockAsync("Papa");
        Assert.Contains("give @a[name=\"Papa\"] structure_block 1", Commands(f));
        await Assert.ThrowsAsync<InvalidOperationException>(() => placer.GiveStructureBlockAsync("Nadie"));

        await placer.GiveBlockAsync("granja", "Papa");
        Assert.Contains("execute in overworld run structure load cubekeeper_bloque:granja_e 11 64 -4", Commands(f));
    }

    [Fact]
    public async Task Saves_the_box_between_two_marked_corners()
    {
        await using var f = new SupervisorFixture();
        var placer = Create(f);
        await Assert.ThrowsAsync<InvalidOperationException>(() => placer.SaveAreaAsync("granja", "overworld", new BlockBox(0, 0, 0, 1, 1, 1)));
        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);
        await f.Supervisor.SendCommandAsync("join Papa 2535400000000001");

        var corner = await placer.WhereIsAsync("Papa");
        Assert.Equal((10, 64, -4), corner.Feet);
        var box = StructurePlacement.Between(corner.Feet, (14, 64, 2), height: 6);
        Assert.Equal("mystructure:granja", await placer.SaveAreaAsync("granja", corner.DimensionName, box));
        Assert.Contains("execute in overworld run structure save mystructure:granja 10 64 -4 14 69 2 true disk true", Commands(f));

        await placer.FlushAsync();
        var commands = Commands(f);
        Assert.Contains("save hold", commands);
        Assert.Contains("save resume", commands);

        await Assert.ThrowsAsync<ArgumentException>(() => placer.SaveAreaAsync("Granja Grande", "overworld", box));
        await Assert.ThrowsAsync<ArgumentException>(() => placer.SaveAreaAsync("grande", "overworld", new BlockBox(0, 0, 0, 100, 1, 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => placer.SaveAreaAsync("granja", "otro; stop", box));
    }

    [Fact]
    public async Task Reports_missing_players_missing_structures_and_bad_input()
    {
        await using var f = new SupervisorFixture();
        var placer = Create(f);
        var size = new StructureSize(1, 1, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => placer.PlaceAsync("cubekeeper:a", size, "Papa", 0, "none")); // parado

        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);
        await f.Supervisor.SendCommandAsync("join Papa 2535400000000001");

        var noPlayer = await Assert.ThrowsAsync<InvalidOperationException>(() => placer.PlaceAsync("cubekeeper:a", size, "Nadie", 0, "none"));
        Assert.Contains("no está en el servidor", noPlayer.Message);
        var noStructure = await Assert.ThrowsAsync<InvalidOperationException>(() => placer.PlaceAsync("cubekeeper:noexiste", size, "Papa", 0, "none"));
        Assert.Contains("Unable to find", noStructure.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => placer.PlaceAsync("cubekeeper:a; stop", size, "Papa", 0, "none"));
        await Assert.ThrowsAsync<ArgumentException>(() => placer.PlaceAsync("cubekeeper:a", size, "Papa", 45, "none"));
        await Assert.ThrowsAsync<ArgumentException>(() => placer.PlaceAsync("cubekeeper:a", size, "Pa\"pa", 0, "none"));
        await Assert.ThrowsAsync<ArgumentException>(() => placer.GiveBlockAsync("Mal Nombre", "Papa"));
        Assert.Equal(ServerStatus.Running, f.Supervisor.Snapshot.Status);
    }
}
