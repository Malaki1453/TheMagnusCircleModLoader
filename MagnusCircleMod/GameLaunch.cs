using System.Diagnostics;

namespace MagnusCircleMod;

public enum LaunchBlock
{
    None,
    NoGame,
    NotInstalled,
    Disabled,
    Unreadable,
    PreloaderMissing
}

public readonly record struct LaunchCheck(bool CanLaunch, string Reason, LaunchBlock Block);

public static class GameLaunch
{
    public static LaunchCheck Check(string? gamePath)
    {
        if (!GameLocator.IsGameFolder(gamePath))
            return Stop(LaunchBlock.NoGame, "Choose the The Magus Circle folder. Play stays off until the mod loader is on.");

        var iniPath = Path.Combine(gamePath!, "doorstop_config.ini");
        if (File.Exists(iniPath))
        {
            if (!TryReadDoorstop(iniPath, out var enabled, out var target))
                return Stop(LaunchBlock.Unreadable, "doorstop_config.ini could not be read. Play stays off.");
            if (!enabled)
                return Stop(LaunchBlock.Disabled, "The mod loader is turned off in doorstop_config.ini. Play stays off so the game is not started without mods.");

            var proxy = HasDoorstopProxy(gamePath!);
            var core = Directory.Exists(Path.Combine(gamePath!, "BepInEx", "core"));
            if (!proxy || !core)
                return Stop(LaunchBlock.NotInstalled, "The mod loader is not installed. Play stays off so the game is not started without it.");
            if (string.IsNullOrWhiteSpace(target) || !TargetExists(gamePath!, target))
                return Stop(LaunchBlock.PreloaderMissing, "The mod loader's preloader is missing. Play stays off so the game is not started without it.");
            return new LaunchCheck(true, "Play starts The Magus Circle with the mod loader. Checked mods load.", LaunchBlock.None);
        }

        return Stop(LaunchBlock.NotInstalled, "The mod loader is not installed. Play stays off so the game is not started without it.");
    }

    public static bool IsRunning()
    {
        var name = Path.GetFileNameWithoutExtension(GameLocator.ExeName);
        var running = Process.GetProcessesByName(name);
        try
        {
            return running.Length > 0;
        }
        finally
        {
            foreach (var process in running)
                process.Dispose();
        }
    }

    private static LaunchCheck Stop(LaunchBlock block, string reason) => new(false, reason, block);

    public static ProcessStartInfo CreateStartInfo(string gamePath)
    {
        var check = Check(gamePath);
        if (!check.CanLaunch)
            throw new InvalidOperationException(check.Reason);

        return new ProcessStartInfo
        {
            FileName = Path.Combine(gamePath, GameLocator.ExeName),
            WorkingDirectory = gamePath,
            UseShellExecute = true
        };
    }

    public static void Start(string gamePath)
    {
        var info = CreateStartInfo(gamePath);
        if (IsRunning())
            throw new InvalidOperationException("The Magus Circle is already running.");

        Process.Start(info);
    }

    private static bool HasDoorstopProxy(string gamePath)
    {
        return File.Exists(Path.Combine(gamePath, "winhttp.dll"))
            || File.Exists(Path.Combine(gamePath, "version.dll"));
    }

    private static bool TargetExists(string gamePath, string target)
    {
        var root = Path.GetFullPath(gamePath);
        var full = Path.GetFullPath(Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
    }

    private static bool TryReadDoorstop(string iniPath, out bool enabled, out string? target)
    {
        enabled = true;
        target = null;
        try
        {
            foreach (var raw in File.ReadAllLines(iniPath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] is '#' or ';' or '[')
                    continue;
                var split = line.IndexOf('=');
                if (split <= 0)
                    continue;
                var key = line[..split].Trim();
                var value = line[(split + 1)..].Trim().Trim('"');
                if (key.Equals("enabled", StringComparison.OrdinalIgnoreCase))
                    enabled = IsTrue(value);
                else if (key.Equals("target_assembly", StringComparison.OrdinalIgnoreCase)
                    || key.Equals("targetAssembly", StringComparison.OrdinalIgnoreCase))
                    target = value;
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsTrue(string value)
    {
        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value == "1"
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}
