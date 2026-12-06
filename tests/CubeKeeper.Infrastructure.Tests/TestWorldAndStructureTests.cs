using System.Text.Json;
using CubeKeeper.Core.Backups;
using CubeKeeper.Core.Properties;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.Worlds;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public class TestWorldAndStructureTests
{
    private static (WorldService Worlds, StructureService Structures, BackupService Backups) Create(SupervisorFixture f)
    {
        var options = Options.Create(new CubeKeeperOptions { DataPath = f.Root });
        var backups = new BackupService(f.Supervisor, new ConsoleCommandRunner(f.Supervisor, f.Console), f.Paths, options, TimeProvider.System, NullLogger<BackupService>.Instance);
        return (new WorldService(f.Supervisor, backups, f.Paths, f.State, TimeProvider.System, NullLogger<WorldService>.Instance),
                new StructureService(backups, NullLogger<StructureService>.Instance),
                backups);
    }

    private static string MakeWorld(SupervisorFixture f, string name)
    {
        var dir = Path.Combine(f.Paths.Server, "worlds", name);
        Directory.CreateDirectory(Path.Combine(dir, "db"));
        File.WriteAllText(Path.Combine(dir, "level.dat"), "nivel");
        return dir;
    }

    private static async Task<ServerPropertiesDocument> PropsAsync(SupervisorFixture f) => await ServerPropertiesDocument.LoadAsync(f.Paths.ServerProperties);

    [Fact]
    public async Task Test_world_changes_settings_and_restores_them_on_the_way_back()
    {
        await using var f = new SupervisorFixture();
        var (worlds, _, backups) = Create(f);
        File.AppendAllText(f.Paths.ServerProperties, "level-name=Casa\ngamemode=survival\ndifficulty=normal\nlevel-seed=1234\n");
        MakeWorld(f, "Casa");

        await worlds.EnterTestWorldAsync();

        var props = await PropsAsync(f);
        Assert.Equal(WorldService.TestWorldName, props.Get("level-name"));
        Assert.Equal("FLAT", props.Get("level-type"));
        Assert.Equal("creative", props.Get("gamemode"));
        Assert.Equal("true", props.Get("allow-cheats"));
        Assert.Equal("", props.Get("level-seed"));
        Assert.Equal("Casa", worlds.TestWorld?.ReturnWorld);
        Assert.Contains(backups.List(), e => e.File.Kind == BackupKind.PreChange && e.File.World == "Casa");
        await Assert.ThrowsAsync<InvalidOperationException>(() => worlds.EnterTestWorldAsync());

        MakeWorld(f, WorldService.TestWorldName);
        Assert.Contains(await worlds.ListAsync(), w => w.IsTestWorld && w.IsActive);

        await worlds.LeaveTestWorldAsync();

        props = await PropsAsync(f);
        Assert.Equal("Casa", props.Get("level-name"));
        Assert.Equal("survival", props.Get("gamemode"));
        Assert.Equal("normal", props.Get("difficulty"));
        Assert.Equal("1234", props.Get("level-seed"));
        Assert.Equal("DEFAULT", props.Get("level-type"));
        Assert.Equal("false", props.Get("allow-cheats"));
        Assert.Null(worlds.TestWorld);
        Assert.True(Directory.Exists(Path.Combine(f.Paths.Server, "worlds", WorldService.TestWorldName)), "el mundo de pruebas se conserva");
        await Assert.ThrowsAsync<InvalidOperationException>(() => worlds.LeaveTestWorldAsync());
    }

    [Fact]
    public async Task Switching_to_another_world_from_the_test_world_also_restores_settings()
    {
        await using var f = new SupervisorFixture();
        var (worlds, _, _) = Create(f);
        File.AppendAllText(f.Paths.ServerProperties, "level-name=Casa\ngamemode=adventure\n");
        MakeWorld(f, "Casa");
        MakeWorld(f, "Otro");

        await worlds.EnterTestWorldAsync();
        await worlds.SwitchAsync("Otro");

        var props = await PropsAsync(f);
        Assert.Equal("Otro", props.Get("level-name"));
        Assert.Equal("adventure", props.Get("gamemode"));
        Assert.Null(f.State.Current.TestWorld);
    }

    [Fact]
    public async Task Lists_structures_saved_in_the_world_database()
    {
        await using var f = new SupervisorFixture();
        var (_, structures, _) = Create(f);
        var dir = MakeWorld(f, "Pruebas");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "leveldb-zlib")))
        {
            File.Copy(file, Path.Combine(dir, "db", Path.GetFileName(file)));
        }

        var list = await structures.ListAsync("Pruebas");

        Assert.Equal(["mystructure:casa", "mystructure:granja", "mystructure:torre"], list.Select(s => s.Id));
        Assert.All(list, s => Assert.Equal(StructureSource.SavedInWorld, s.Source));
        Assert.Equal("granja", list[1].ShortName);
        Assert.Equal("GRANJA-v2"u8.ToArray(), await structures.ReadAsync("Pruebas", "mystructure:granja", StructureSource.SavedInWorld));
        Assert.Null(await structures.ReadAsync("Pruebas", "mystructure:borrada", StructureSource.SavedInWorld));
        // El contenido de prueba no es una estructura de verdad: no se puede llevar a otro mundo.
        MakeWorld(f, "Casa");
        await Assert.ThrowsAsync<InvalidDataException>(() => structures.CopyAsync("Pruebas", "mystructure:granja", StructureSource.SavedInWorld, "Casa", "granja"));
    }

    [Fact]
    public async Task Upload_and_copy_put_structures_in_an_enabled_pack_with_a_backup_first()
    {
        await using var f = new SupervisorFixture();
        var (_, structures, backups) = Create(f);
        var casa = MakeWorld(f, "Casa");
        MakeWorld(f, "Pruebas");

        var id = await structures.UploadAsync("Pruebas", new MemoryStream(StructureTestData.Mcstructure(4, 2, 6)), "granja");
        Assert.Equal("cubekeeper:granja", id);
        var listed = Assert.Single(await structures.ListAsync("Pruebas"));
        Assert.Equal(StructureSource.CubeKeeperPack, listed.Source);
        Assert.Equal("4×2×6", listed.Size?.ToString());

        var copied = await structures.CopyAsync("Pruebas", listed.Id, listed.Source, "Casa", "granja_buena");
        Assert.Equal("cubekeeper:granja_buena", copied);
        Assert.True(File.Exists(Path.Combine(casa, "behavior_packs", StructureService.PackFolder, "structures", "cubekeeper", "granja_buena.mcstructure")));
        Assert.Contains(backups.List(), e => e.File.Kind == BackupKind.PreChange && e.File.World == "Casa");

        using (var packs = JsonDocument.Parse(File.ReadAllText(Path.Combine(casa, "world_behavior_packs.json"))))
        {
            var pack = Assert.Single(packs.RootElement.EnumerateArray());
            Assert.Equal(StructureService.PackUuid.ToString(), pack.GetProperty("pack_id").GetString());
        }
        var manifest = Path.Combine(casa, "behavior_packs", StructureService.PackFolder, "manifest.json");
        Assert.Contains("\"data\"", File.ReadAllText(manifest));
        // Un bloque de estructuras preparado por orientación.
        Assert.Equal(["granja_buena_e", "granja_buena_n", "granja_buena_o", "granja_buena_s"],
            Directory.GetFiles(Path.Combine(casa, "behavior_packs", StructureService.PackFolder, "structures", StructureService.HelperNamespace))
                .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal));
        Assert.NotNull(structures.PackChangedAt("Casa"));

        // Cada cambio sube la versión para que las consolas vuelvan a descargar el paquete.
        await structures.UploadAsync("Casa", new MemoryStream(StructureTestData.Mcstructure(1, 1, 1)), "otra");
        await structures.RemoveAsync("Casa", "cubekeeper:otra");
        using (var m = JsonDocument.Parse(File.ReadAllText(manifest)))
        {
            Assert.Equal(2, m.RootElement.GetProperty("header").GetProperty("version")[2].GetInt32());
        }
        Assert.Equal(["cubekeeper:granja_buena"], (await structures.ListAsync("Casa")).Select(s => s.Id));
    }

    [Fact]
    public async Task Rejects_bad_names_bad_files_and_missing_worlds()
    {
        await using var f = new SupervisorFixture();
        var (_, structures, _) = Create(f);
        MakeWorld(f, "Casa");
        var ok = StructureTestData.Mcstructure(2, 2, 2);

        await Assert.ThrowsAsync<ArgumentException>(() => structures.UploadAsync("Casa", new MemoryStream(ok), "Mi Casa"));
        await Assert.ThrowsAsync<ArgumentException>(() => structures.UploadAsync("Casa", new MemoryStream(ok), "../fuera"));
        await Assert.ThrowsAsync<ArgumentException>(() => structures.ListAsync("../.."));
        await Assert.ThrowsAsync<InvalidDataException>(() => structures.UploadAsync("Casa", new MemoryStream("hola"u8.ToArray()), "hola"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => structures.UploadAsync("NoExiste", new MemoryStream(ok), "casa"));
        Assert.Empty(await structures.ListAsync("Casa"));
    }
}
