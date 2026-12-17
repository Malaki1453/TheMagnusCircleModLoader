using System.IO.Compression;
using MagnusCircleMod;
using Xunit;

namespace MagnusCircleMod.Tests;

public class ModLibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcm-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Import_enables_a_thunderstore_zip_and_disable_removes_only_that_mod()
    {
        var game = FakeGame();
        var library = new ModLibrary(Path.Combine(_root, "lib"));
        library.SetGamePath(game);
        var stranger = Path.Combine(game, "BepInEx", "plugins", "AlreadyThere.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(stranger)!);
        File.WriteAllBytes(stranger, [9, 9, 9]);

        var zip = Zip(
            ("manifest.json", """{"name":"Spark","version_number":"1.2.0","description":"Adds a spark."}"""u8.ToArray()),
            ("README.md", "hello"u8.ToArray()),
            ("icon.png", [1, 2, 3]),
            ("BepInEx/plugins/Malaki-Spark/Spark.dll", [7, 7, 7]));
        var named = Path.Combine(_root, "Malaki-Spark-1.2.0.zip");
        File.Move(zip, named);

        var mod = library.ImportZip(named);

        Assert.Equal("Malaki-Spark", mod.Id);
        Assert.Equal("Spark", mod.Name);
        Assert.Equal("1.2.0", mod.Version);
        Assert.Equal("Malaki", mod.Author);
        Assert.True(mod.Enabled);
        Assert.Equal(new byte[] { 7, 7, 7 }, File.ReadAllBytes(Path.Combine(game, "BepInEx", "plugins", "Malaki-Spark", "Spark.dll")));

        library.SetEnabled(mod.Id, false);

        Assert.False(library.Mods.Single().Enabled);
        Assert.False(File.Exists(Path.Combine(game, "BepInEx", "plugins", "Malaki-Spark", "Spark.dll")));
        Assert.False(Directory.Exists(Path.Combine(game, "BepInEx", "plugins", "Malaki-Spark")));
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(stranger));
    }

    [Fact]
    public void Loose_dll_lands_under_the_mod_folder()
    {
        var game = FakeGame();
        var library = new ModLibrary(Path.Combine(_root, "lib"));
        library.SetGamePath(game);
        var zip = Zip(("ExtraSpell.dll", [4, 5]));

        var mod = library.ImportZip(zip);

        Assert.True(mod.Enabled);
        Assert.True(File.Exists(Path.Combine(game, "BepInEx", "plugins", mod.Id, "ExtraSpell.dll")));
    }

    [Fact]
    public void Plugins_prefix_and_wrapped_folder_are_accepted()
    {
        var game = FakeGame();
        var library = new ModLibrary(Path.Combine(_root, "lib"));
        library.SetGamePath(game);
        var zip = Zip(
            ("Packed/manifest.json", """{"name":"Ink","version_number":"0.1.0","description":""}"""u8.ToArray()),
            ("Packed/plugins/Ink.dll", [3]));

        var mod = library.ImportZip(zip);

        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(Path.Combine(game, "BepInEx", "plugins", "Ink.dll")));
        Assert.Equal("Ink", mod.Name);
    }

    [Fact]
    public void Zip_slip_is_rejected()
    {
        var zip = Zip(("../outside.dll", [1]));
        var error = Assert.Throws<InvalidOperationException>(() => ZipImporter.Read(zip));
        Assert.Contains("unsafe", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Import_refuses_to_overwrite_a_file_it_did_not_install()
    {
        var game = FakeGame();
        var library = new ModLibrary(Path.Combine(_root, "lib"));
        library.SetGamePath(game);
        var manual = Path.Combine(game, "BepInEx", "plugins", "Manual.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(manual)!);
        File.WriteAllBytes(manual, [1, 1]);
        var zip = Zip(("plugins/Manual.dll", [2, 2]));

        var error = Assert.Throws<InvalidOperationException>(() => library.ImportZip(zip));

        Assert.Contains("did not put it there", error.Message);
        Assert.Equal(new byte[] { 1, 1 }, File.ReadAllBytes(manual));
        Assert.False(library.Mods.Single().Enabled);
    }

    [Fact]
    public void Remove_deletes_the_deployed_plugin()
    {
        var game = FakeGame();
        var library = new ModLibrary(Path.Combine(_root, "lib"));
        library.SetGamePath(game);
        var mod = library.ImportZip(Zip(("plugins/Gone.dll", [8])));

        library.Remove(mod.Id);

        Assert.Empty(library.Mods);
        Assert.False(File.Exists(Path.Combine(game, "BepInEx", "plugins", "Gone.dll")));
    }

    [Fact]
    public void Game_locator_reads_the_steam_library_manifest()
    {
        var library = Path.Combine(_root, "SteamLibrary");
        var game = Path.Combine(library, "steamapps", "common", "Custom Folder");
        Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game, GameLocator.ExeName), [1]);
        File.WriteAllText(
            Path.Combine(library, "steamapps", "appmanifest_2796640.acf"),
            """
            "AppState"
            {
                "appid"		"2796640"
                "installdir"		"Custom Folder"
            }
            """);
        var vdf = Path.Combine(_root, "libraryfolders.vdf");
        File.WriteAllText(vdf, """
            "libraryfolders"
            {
                "0"
                {
                    "path"		"__PATH__"
                }
            }
            """.Replace("__PATH__", library.Replace("\\", "\\\\")));

        Assert.Equal(game, GameLocator.Find(vdf));
        Assert.True(GameLocator.IsGameFolder(game));
        Assert.False(GameLocator.IsBepInExInstalled(game));
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "core"));
        Assert.True(GameLocator.IsBepInExInstalled(game));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string FakeGame()
    {
        var game = Path.Combine(_root, "game");
        Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game, GameLocator.ExeName), [1]);
        return game;
    }

    private string Zip(params (string Name, byte[] Bytes)[] files)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        Directory.CreateDirectory(_root);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in files)
        {
            var entry = archive.CreateEntry(name.Replace('\\', '/'));
            using var stream = entry.Open();
            stream.Write(bytes, 0, bytes.Length);
        }

        return path;
    }
}
