using System.Text;
using CubeKeeper.Core.Worlds;

namespace CubeKeeper.Core.Tests;

/// <summary>
/// Bases de datos generadas con la librería LevelDB oficial: 800 claves binarias (como las de los chunks), varias
/// estructuras y, después de compactar, cambios que solo están en el registro (.log): «granja» actualizada, «borrada»
/// borrada y «torre» nueva. La copia «zlib» tiene los bloques comprimidos como Bedrock (deflate sin cabecera).
/// </summary>
public class LevelDbReaderTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    [Theory]
    [InlineData("leveldb-snappy")]
    [InlineData("leveldb-zlib")]
    public void Reads_the_latest_live_value_of_each_key_with_the_prefix(string fixture)
    {
        var entries = LevelDbReader.ReadPrefix(Fixture(fixture), "structuretemplate_");

        Assert.Equal(
            ["structuretemplate_mystructure:casa", "structuretemplate_mystructure:granja", "structuretemplate_mystructure:torre"],
            entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("GRANJA-v2", Encoding.UTF8.GetString(entries["structuretemplate_mystructure:granja"]));
        Assert.Equal("CASA", Encoding.UTF8.GetString(entries["structuretemplate_mystructure:casa"]));
        Assert.Equal("TORRE", Encoding.UTF8.GetString(entries["structuretemplate_mystructure:torre"]));
    }

    [Fact]
    public void Ignores_other_keys_and_damaged_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cubekeeper-ldb-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(Fixture("leveldb-zlib")))
            {
                File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            }
            File.WriteAllBytes(Path.Combine(dir, "000009.ldb"), [1, 2, 3, 4, 5]);
            File.WriteAllText(Path.Combine(dir, "MANIFEST-000002"), "no es una tabla");

            var entries = LevelDbReader.ReadPrefix(dir, "~local_player");
            Assert.Equal("jugador", Encoding.UTF8.GetString(Assert.Single(entries).Value));
            Assert.Empty(LevelDbReader.ReadPrefix(dir, "nada_"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
