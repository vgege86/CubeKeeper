using System.Text;
using CubeKeeper.Core.Worlds;
using CubeKeeper.Infrastructure.Backups;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.Worlds;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeKeeper.Infrastructure.Tests;

public class StructureLibraryTests
{
    private static (StructureLibrary Library, StructureService Structures) Create(SupervisorFixture f)
    {
        var options = Options.Create(new CubeKeeperOptions { DataPath = f.Root });
        var backups = new BackupService(f.Supervisor, new ConsoleCommandRunner(f.Supervisor, f.Console), f.Paths, options, TimeProvider.System, NullLogger<BackupService>.Instance);
        var structures = new StructureService(backups, NullLogger<StructureService>.Instance);
        return (new StructureLibrary(f.Paths, structures, NullLogger<StructureLibrary>.Instance), structures);
    }

    private static void MakeWorld(SupervisorFixture f, string name)
    {
        var dir = Path.Combine(f.Paths.Server, "worlds", name);
        Directory.CreateDirectory(Path.Combine(dir, "db"));
        File.WriteAllText(Path.Combine(dir, "level.dat"), "nivel");
    }

    [Fact]
    public async Task Keeps_structures_apart_from_worlds_and_takes_them_to_any_world()
    {
        await using var f = new SupervisorFixture();
        var (library, structures) = Create(f);
        MakeWorld(f, "Pruebas");
        MakeWorld(f, "Casa");
        var changes = 0;
        library.Changed += () => changes++;

        Assert.Empty(await library.ListAsync());

        // De un mundo a la biblioteca.
        var torre = await structures.ImportAsync("Pruebas", "torre", StructureTestData.Mcstructure(3, 5, 3));
        await library.AddFromWorldAsync("Pruebas", torre, StructureSource.CubeKeeperPack, "torre");
        // Y una subida.
        await library.UploadAsync(new MemoryStream(StructureTestData.Mcstructure(2, 2, 2)), "caseta");

        var list = await library.ListAsync();
        Assert.Equal(["caseta", "torre"], list.Select(e => e.Name));
        Assert.Equal(new StructureSize(3, 5, 3), list[1].Size);
        Assert.Equal("de «Pruebas»", list[1].Origin);
        Assert.Equal("subida", list[0].Origin);
        Assert.True(File.Exists(Path.Combine(f.Root, "structures", "torre.mcstructure")));
        Assert.Equal(2, changes);

        // Sigue en la biblioteca aunque se quite del mundo.
        await structures.RemoveAsync("Pruebas", torre);
        Assert.NotNull(await library.ReadAsync("torre"));

        // De la biblioteca a otro mundo, con otro nombre.
        var id = await library.CopyToWorldAsync("torre", "Casa", "torre_grande");
        Assert.Equal("cubekeeper:torre_grande", id);
        Assert.Contains(await structures.ListAsync("Casa"), s => s.Id == id && s.Size == new StructureSize(3, 5, 3));

        await library.DeleteAsync("torre");
        Assert.Equal(["caseta"], (await library.ListAsync()).Select(e => e.Name));
        Assert.Null(await library.ReadAsync("torre"));
    }

    [Fact]
    public async Task Refuses_duplicates_bad_names_and_files_that_are_not_structures()
    {
        await using var f = new SupervisorFixture();
        var (library, _) = Create(f);

        await library.UploadAsync(new MemoryStream(StructureTestData.Mcstructure(1, 1, 1)), "casa");
        var dup = await Assert.ThrowsAsync<InvalidOperationException>(() => library.UploadAsync(new MemoryStream(StructureTestData.Mcstructure(1, 1, 1)), "casa"));
        Assert.Contains("Ya hay una «casa»", dup.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => library.UploadAsync(new MemoryStream(StructureTestData.Mcstructure(1, 1, 1)), "../fuera"));
        await Assert.ThrowsAsync<InvalidDataException>(() => library.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes("no soy NBT")), "otra"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.CopyToWorldAsync("no_existe", "Casa", "x"));
        Assert.Null(await library.ReadAsync("../../state"));
        Assert.Single(await library.ListAsync());
    }

    [Fact]
    public void Preview_cache_draws_each_content_once()
    {
        var cache = new StructurePreviewCache();
        var data = StructureTestData.Mcstructure(1, 1, 1);
        var (png, etag) = cache.Get(data);
        Assert.NotNull(png);
        var (again, etag2) = cache.Get((byte[])data.Clone());
        Assert.Same(png, again);
        Assert.Equal(etag, etag2);
        Assert.Null(cache.Get(Encoding.UTF8.GetBytes("nada")).Png);
    }
}
