using CubeKeeper.Core.Server;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Game;
using CubeKeeper.Infrastructure.Players;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.State;
using CubeKeeper.Infrastructure.Worlds;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public class SelfTestServiceTests
{
    private static SelfTestService Create(SupervisorFixture f)
    {
        var runner = new ConsoleCommandRunner(f.Supervisor, f.Console);
        var presence = new StructurePlacerTests.Presence("Papa");
        var positions = new PlayerPositionService(f.Supervisor, runner, presence);
        var backups = new BackupService(f.Supervisor, runner, f.Paths, Options.Create(new CubeKeeperOptions { DataPath = f.Root }), TimeProvider.System, NullLogger<BackupService>.Instance);
        var worlds = new WorldService(f.Supervisor, backups, f.Paths, f.State, TimeProvider.System, NullLogger<WorldService>.Instance);
        return new SelfTestService(f.Supervisor, runner, positions,
            new StructurePlacer(f.Supervisor, runner, positions, NullLogger<StructurePlacer>.Instance),
            new TeleportService(runner, positions, backups, f.State, NullLogger<TeleportService>.Instance),
            worlds, f.State, TimeProvider.System, NullLogger<SelfTestService>.Instance);
    }

    [Fact]
    public async Task Only_runs_in_the_test_world_with_the_server_running()
    {
        await using var f = new SupervisorFixture();
        var test = Create(f);
        var stopped = await Assert.ThrowsAsync<InvalidOperationException>(() => test.RunAsync("Papa"));
        Assert.Contains("Arranca", stopped.Message);

        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);
        var notTest = await Assert.ThrowsAsync<InvalidOperationException>(() => test.RunAsync("Papa"));
        Assert.Contains("mundo de pruebas", notTest.Message);
    }

    [Fact]
    public async Task Checks_every_step_against_the_server_and_cleans_up()
    {
        await using var f = new SupervisorFixture();
        var test = Create(f);
        f.State.Update(s => s with { TestWorld = new TestWorldSession("Casa", [], DateTimeOffset.UtcNow) });
        await f.Supervisor.StartAsync();
        await f.WaitForStatusAsync(ServerStatus.Running);

        // Sin el jugador dentro: lo dice y para.
        var none = await test.RunAsync("Papa");
        Assert.Equal(SelfTestStatus.Failed, Assert.Single(none).Status);
        Assert.Null(f.State.Current.LastSelfTest); // sin jugador no se ha comprobado nada

        await f.Supervisor.SendCommandAsync("join Papa 2535400000000001");
        var reported = new List<SelfTestStep>();
        var steps = await test.RunAsync("Papa", new Progress<SelfTestStep>(reported.Add));

        Assert.All(steps, s => Assert.True(s.Status == SelfTestStatus.Ok, $"{s.Name}: {s.Detail} ({s.Reply})"));
        Assert.Equal(["Leer la posición", "Órdenes desde la consola", "Guardar una estructura", "Giro de 90°", "Giro de 180°",
            "Espejo X", "Espejo Z", "Giro de 90° con espejo X", "Colocar delante", "Deshacer", "Llevar a"], steps.Select(s => s.Name));
        Assert.Contains("10, 64, -4", steps[0].Detail);

        // Lo construido encima del jugador se borra al acabar.
        var commands = StructurePlacerTests.Commands(f);
        Assert.Contains("execute in overworld run fill 12 67 -2 14 67 -1 air", commands);
        Assert.Contains("structure delete " + SelfTestService.TestStructure, commands);

        var report = SelfTestService.Report(steps, "1.26.0.2");
        Assert.Contains("[OK] Giro de 90°", report);
        Assert.Contains("BDS 1.26.0.2", report);

        var last = Assert.IsType<SelfTestRecord>(f.State.Current.LastSelfTest);
        Assert.Equal(0, last.Failed);
        Assert.Equal(f.Supervisor.Snapshot.RunningVersion, last.Version);
        Assert.Null(test.Reminder(last.Version));
    }

    [Fact]
    public void Reminds_when_never_checked_the_version_changed_or_something_failed()
    {
        var at = DateTimeOffset.UtcNow;
        Assert.Null(SelfTestService.Remind(null, null)); // sin saber la versión, no se dice nada
        Assert.Equal(SelfTestReminderReason.Never, SelfTestService.Remind(null, "1.26.0.2")?.Reason);
        Assert.Null(SelfTestService.Remind(new SelfTestRecord(at, "1.26.0.2", 0, 1), "1.26.0.2"));

        var changed = SelfTestService.Remind(new SelfTestRecord(at, "1.26.0.2", 0, 0), "1.26.10.4");
        Assert.Equal(SelfTestReminderReason.VersionChanged, changed?.Reason);
        Assert.Contains("1.26.10.4", changed!.Text);
        Assert.Contains("1.26.0.2", changed.Text);

        Assert.Equal(SelfTestReminderReason.Failed, SelfTestService.Remind(new SelfTestRecord(at, "1.26.0.2", 2, 0), "1.26.0.2")?.Reason);
    }
}
