using System.IO.Compression;
using MagnusCircleMod;
using Xunit;

namespace MagnusCircleMod.Tests;

public class GameLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcm-launch-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Play_stays_off_when_the_mod_loader_is_missing()
    {
        var game = FakeGame();

        var check = GameLaunch.Check(game);

        Assert.False(check.CanLaunch);
        var error = Assert.Throws<InvalidOperationException>(() => GameLaunch.CreateStartInfo(game));
        Assert.Contains("not installed", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Play_stays_off_when_doorstop_is_disabled()
    {
        var game = InstallLoader(enabled: false);

        var check = GameLaunch.Check(game);

        Assert.False(check.CanLaunch);
        Assert.Contains("turned off", check.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Play_starts_the_game_only_when_the_loader_is_on()
    {
        var game = InstallLoader(enabled: true);

        var check = GameLaunch.Check(game);
        var info = GameLaunch.CreateStartInfo(game);

        Assert.True(check.CanLaunch);
        Assert.Equal(Path.Combine(game, GameLocator.ExeName), info.FileName);
        Assert.Equal(game, info.WorkingDirectory);
    }

    [Fact]
    public void A_core_folder_alone_does_not_count_as_the_loader()
    {
        var game = FakeGame();
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "core"));

        Assert.True(GameLocator.IsBepInExInstalled(game));
        Assert.False(GameLaunch.Check(game).CanLaunch);
    }

    [Fact]
    public void A_turned_off_loader_is_not_treated_as_missing()
    {
        var game = FakeGame();
        File.WriteAllText(Path.Combine(game, "doorstop_config.ini"), "enabled=false\r\n");

        Assert.Equal(LaunchBlock.Disabled, GameLaunch.Check(game).Block);
    }

    [Fact]
    public void Extract_installs_the_loader_and_leaves_existing_plugins()
    {
        var game = FakeGame();
        var plugin = Path.Combine(game, "BepInEx", "plugins", "Already.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllBytes(plugin, [4, 4]);
        var zip = Path.Combine(_root, "loader.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "winhttp.dll", [1]);
            WriteEntry(archive, "doorstop_config.ini", "enabled=true\r\ntarget_assembly=BepInEx\\core\\BepInEx.Unity.Mono.Preloader.dll\r\n"u8.ToArray());
            WriteEntry(archive, "BepInEx/core/BepInEx.Unity.Mono.Preloader.dll", [2]);
            WriteEntry(archive, "changelog.txt", "notes"u8.ToArray());
        }

        BepInExInstaller.Extract(zip, game);

        Assert.True(GameLaunch.Check(game).CanLaunch);
        Assert.Equal(new byte[] { 4, 4 }, File.ReadAllBytes(plugin));
    }

    [Fact]
    public void Extract_rejects_a_file_outside_the_loader()
    {
        var game = FakeGame();
        var zip = Path.Combine(_root, "bad.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            WriteEntry(archive, "UnityPlayer.dll", [9]);

        var error = Assert.Throws<InvalidOperationException>(() => BepInExInstaller.Extract(zip, game));

        Assert.Contains("unexpected", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(game, "UnityPlayer.dll")));
    }

    [Fact]
    public void Official_package_extracts_into_a_loader_play_can_use()
    {
        var package = Path.Combine(Path.GetTempPath(), "bepinex-mono-win-x64.zip");
        Assert.True(File.Exists(package));
        var game = FakeGame();

        BepInExInstaller.Extract(package, game);

        var check = GameLaunch.Check(game);
        Assert.True(check.CanLaunch, check.Reason);
        Assert.True(File.Exists(Path.Combine(game, "winhttp.dll")));
        Assert.True(File.Exists(Path.Combine(game, "BepInEx", "core", "BepInEx.Unity.Mono.Preloader.dll")));
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }

    [Fact]
    public void BepInEx_6_doorstop_config_is_accepted()
    {
        var game = FakeGame();
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "core"));
        File.WriteAllBytes(Path.Combine(game, "winhttp.dll"), [1]);
        File.WriteAllBytes(Path.Combine(game, "BepInEx", "core", "BepInEx.Unity.Mono.Preloader.dll"), [1]);
        File.WriteAllText(Path.Combine(game, "doorstop_config.ini"), """
            [General]
            enabled = true
            target_assembly = BepInEx\core\BepInEx.Unity.Mono.Preloader.dll
            """);

        Assert.True(GameLaunch.Check(game).CanLaunch);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string FakeGame()
    {
        var game = Path.Combine(_root, "game-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game, GameLocator.ExeName), [1]);
        return game;
    }

    private string InstallLoader(bool enabled)
    {
        var game = FakeGame();
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "core"));
        File.WriteAllBytes(Path.Combine(game, "winhttp.dll"), [1]);
        File.WriteAllBytes(Path.Combine(game, "BepInEx", "core", "BepInEx.Preloader.dll"), [1]);
        File.WriteAllText(Path.Combine(game, "doorstop_config.ini"),
            "[UnityDoorstop]\r\nenabled=" + (enabled ? "true" : "false") + "\r\ntargetAssembly=BepInEx\\core\\BepInEx.Preloader.dll\r\n");
        return game;
    }
}
