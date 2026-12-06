using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Game;
using CubeKeeper.Core.Server;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Game;
using CubeKeeper.Infrastructure.Players;
using CubeKeeper.Infrastructure.Process;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public class TeleportServiceTests
{
    private static (TeleportService Teleport, PlayerPositionService Positions, StructurePlacerTests.Presence Presence) Create(SupervisorFixture f)
    {
        var runner = new ConsoleCommandRunner(f.Supervisor, f.Console);
        var presence = new StructurePlacerTests.Presence("Papa", "Peque");
        var positions = new PlayerPositionService(f.Supervisor, runner, presence);
        var backups = new BackupService(f.Supervisor, runner, f.Paths, Options.Create(new CubeKeeperOptions { DataPath = f.Root }), TimeProvider.System, NullLogger<BackupService>.Instance);
        return (new TeleportService(runner, positions, backups, f.State, NullLogger<TeleportService>.Instance), positions, presence);
    }

    private static async Task StartWithPlayersAsync(SupervisorFixture f)
    {
        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);
        await f.Supervisor.SendCommandAsync("join Papa 2535400000000001");
        await f.Supervisor.SendCommandAsync("join Peque 2535400000000002");
    }

    [Fact]
    public async Task Locates_every_player_without_filling_the_console()
    {
        await using var f = new SupervisorFixture();
        var (_, positions, presence) = Create(f);
        Assert.Empty(await positions.LocateAllAsync()); // parado
        await StartWithPlayersAsync(f);
        presence.Online = [.. presence.Online, new CubeKeeper.Core.Players.OnlinePlayer("SeFue", null, DateTimeOffset.UtcNow)];

        var all = await positions.LocateAllAsync();

        Assert.Equal(["Papa", "Peque"], all.Select(p => p.Name));
        Assert.Equal((10, 64, -4), all[0].Position.Feet);
        Assert.Equal((18, 64, -4), all[1].Position.Feet);
        Assert.Null(await positions.LocateAsync("SeFue"));
        Assert.DoesNotContain(f.Console.Snapshot(), l => l.Text.Contains("querytarget") || l.Text.Contains("Target data"));
    }

    [Fact]
    public async Task Saves_waypoints_per_world_and_teleports()
    {
        await using var f = new SupervisorFixture();
        var (teleport, _, _) = Create(f);
        await StartWithPlayersAsync(f);

        var casa = await teleport.SaveHereAsync("Casa", "Papa");
        Assert.Equal(new Waypoint("Casa", 0, 10, 64, -4), casa);
        await teleport.AddAsync("Mina", 1, 5, 40, 5);
        await teleport.AddAsync("casa", 0, 1, 70, 1); // mismo nombre (sin mirar mayúsculas): lo cambia
        Assert.Equal(["casa", "Mina"], (await teleport.ListAsync()).Select(w => w.Name));
        Assert.Single(f.State.Current.Waypoints);

        await teleport.ToWaypointAsync("Peque", "CASA");
        await teleport.ToPlayerAsync("Peque", "Papa");
        await teleport.ToCoordinatesAsync("Peque", 0, 100, null, -200);
        await teleport.ToCoordinatesAsync("Peque", 1, 7, 50, 7);
        var commands = StructurePlacerTests.Commands(f);
        Assert.Contains("execute in overworld run tp @a[name=\"Peque\"] 1 70 1 true", commands);
        Assert.Contains("tp @a[name=\"Peque\"] @a[name=\"Papa\"]", commands);
        Assert.Contains("execute in overworld run spreadplayers 100 -200 0 1 @a[name=\"Peque\"]", commands);
        Assert.Contains("execute in nether run tp @a[name=\"Peque\"] 7 50 7 true", commands);

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() => teleport.ToCoordinatesAsync("Peque", 0, 0, 0, 0));
        Assert.Contains("blocks in the way", blocked.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => teleport.ToPlayerAsync("Nadie", "Papa"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => teleport.ToWaypointAsync("Peque", "No existe"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => teleport.SaveHereAsync("Otro", "Nadie"));
        await Assert.ThrowsAsync<ArgumentException>(() => teleport.ToCoordinatesAsync("Peque", 1, 0, null, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => teleport.ToPlayerAsync("Peque", "Peque"));
        await Assert.ThrowsAsync<ArgumentException>(() => teleport.AddAsync("", 0, 0, 64, 0));

        await teleport.DeleteAsync("CASA");
        Assert.Equal(["Mina"], (await teleport.ListAsync()).Select(w => w.Name));
    }

    [Fact]
    public async Task Live_positions_are_shared_and_remember_where_leavers_were()
    {
        await using var f = new SupervisorFixture();
        var (teleport, positions, presence) = Create(f);
        var backups = new BackupService(f.Supervisor, new ConsoleCommandRunner(f.Supervisor, f.Console), f.Paths,
            Options.Create(new CubeKeeperOptions { DataPath = f.Root }), TimeProvider.System, NullLogger<BackupService>.Instance);
        using var live = new LivePositions(positions, presence, f.Supervisor, backups, f.State, TimeProvider.System, NullLogger<LivePositions>.Instance);
        var updates = 0;
        live.Updated += () => updates++;

        await live.RefreshAsync(); // parado: nada
        Assert.Empty(live.Current);
        Assert.Equal(0, updates);

        await StartWithPlayersAsync(f);
        await live.RefreshAsync();
        Assert.Equal(["Papa", "Peque"], live.Current.Select(l => l.Name));
        Assert.Equal(1, updates);

        // Peque se va: queda apuntado dónde estaba.
        presence.Online = presence.Online.Where(p => p.Name == "Papa").ToList();
        var seen = 0;
        live.LastSeenChanged += () => seen++;
        await live.SaveLeaversAsync();
        var last = Assert.Single(await live.LastSeenAsync());
        Assert.Equal(("Peque", 0, 18, 64, -4), (last.Player, last.Dimension, last.X, last.Y, last.Z));
        Assert.Equal(1, seen);
        await live.SaveLeaversAsync(); // sin cambios: no se repite
        Assert.Equal(1, seen);

        // Todos a casa con una sola orden.
        await teleport.SaveHereAsync("Casa", "Papa");
        var casa = await teleport.AllToWaypointAsync("casa");
        Assert.Equal("Casa", casa.Name);
        Assert.Contains("execute in overworld run tp @a 10 64 -4 true", StructurePlacerTests.Commands(f));
        await Assert.ThrowsAsync<InvalidOperationException>(() => teleport.AllToWaypointAsync("Nada"));

        using (live.Watch())
        {
        }
    }
}
