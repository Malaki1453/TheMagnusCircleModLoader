using System.Text.RegularExpressions;

namespace MagnusCircleMod;

public static class GameLocator
{
    public const string ExeName = "The Magus Circle.exe";
    public const string AppId = "2796640";

    public static string? Find(string? libraryFoldersFile = null)
    {
        var vdf = libraryFoldersFile ?? DefaultLibraryFile();
        if (vdf == null)
            return null;

        foreach (var library in ReadLibraryPaths(vdf))
        {
            var hit = LookInLibrary(library);
            if (hit != null)
                return hit;
        }

        return null;
    }

    public static bool IsGameFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        return File.Exists(Path.Combine(path, ExeName));
    }

    public static bool IsBepInExInstalled(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;
        return Directory.Exists(Path.Combine(gamePath, "BepInEx", "core"));
    }

    public static string? DefaultLibraryFile()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps", "libraryfolders.vdf"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam", "steamapps", "libraryfolders.vdf")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static IReadOnlyList<string> ReadLibraryPaths(string libraryFoldersFile)
    {
        var text = File.ReadAllText(libraryFoldersFile);
        var found = new List<string>();
        foreach (Match match in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
        {
            var path = match.Groups[1].Value.Replace("\\\\", "\\");
            if (path.Length > 0)
                found.Add(path);
        }

        return found;
    }

    private static string? LookInLibrary(string library)
    {
        var common = Path.Combine(library, "steamapps", "common");
        var manifest = Path.Combine(library, "steamapps", "appmanifest_" + AppId + ".acf");
        if (File.Exists(manifest))
        {
            var text = File.ReadAllText(manifest);
            var install = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"");
            if (install.Success)
            {
                var folder = Path.Combine(common, install.Groups[1].Value);
                if (IsGameFolder(folder))
                    return folder;
            }
        }

        var fallback = Path.Combine(common, "The Magus Circle");
        return IsGameFolder(fallback) ? fallback : null;
    }
}
