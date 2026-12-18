using System.IO.Compression;

namespace MagnusCircleMod;

public static class BepInExInstaller
{
    public const string DownloadUrl = "https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.Mono-win-x64-6.0.0-be.794%2B54792c7.zip";
    public const string PackageFileName = "BepInEx-Unity.Mono-win-x64-6.0.0-be.794.zip";

    private static readonly HashSet<string> RootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "winhttp.dll",
        "version.dll",
        "doorstop_config.ini",
        "changelog.txt",
        ".doorstop_version"
    };

    public static async Task InstallAsync(string gamePath, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var check = GameLaunch.Check(gamePath);
        if (check.CanLaunch)
            return;
        if (check.Block != LaunchBlock.NotInstalled)
            throw new InvalidOperationException(check.Reason);
        if (GameLaunch.IsRunning())
            throw new InvalidOperationException("Close The Magus Circle before BepInEx can be installed.");

        var cache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MagnusCircleModManager",
            "cache");
        Directory.CreateDirectory(cache);
        var zipPath = Path.Combine(cache, PackageFileName);
        if (!File.Exists(zipPath))
            await DownloadAsync(zipPath, progress, cancellationToken);

        progress?.Report("Installing BepInEx…");
        try
        {
            Extract(zipPath, gamePath);
        }
        catch
        {
            if (File.Exists(zipPath))
                File.Delete(zipPath);
            throw;
        }

        var after = GameLaunch.Check(gamePath);
        if (!after.CanLaunch)
            throw new InvalidOperationException(after.Reason);
    }

    public static void Extract(string zipPath, string gamePath)
    {
        if (!GameLocator.IsGameFolder(gamePath))
            throw new InvalidOperationException("Choose the The Magus Circle folder first.");

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            var relative = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (!IsLoaderFile(relative))
                throw new InvalidOperationException("The BepInEx download contains an unexpected file: " + relative);

            var destination = Path.GetFullPath(Path.Combine(gamePath, relative.Replace('/', Path.DirectorySeparatorChar)));
            var root = Path.GetFullPath(gamePath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The BepInEx download contains an unsafe path.");

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    public static async Task DownloadAsync(string destination, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var partial = destination + ".partial";
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        using var response = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using (var output = File.Create(partial))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (total is > 0)
                    progress?.Report("Downloading BepInEx… " + (received * 100 / total.Value) + "%");
                else
                    progress?.Report("Downloading BepInEx…");
            }
        }

        if (File.Exists(destination))
            File.Delete(destination);
        File.Move(partial, destination);
    }

    private static bool IsLoaderFile(string relative)
    {
        if (relative.Length == 0 || relative.Contains(':') || relative.Split('/').Any(part => part is "" or "." or ".."))
            return false;
        if (relative.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
            return true;
        return !relative.Contains('/') && RootFiles.Contains(relative);
    }
}
