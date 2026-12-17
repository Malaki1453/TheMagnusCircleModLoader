using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace MagnusCircleMod;

public sealed class ImportedMod
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string Author { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<ModPayload> Files { get; init; }
}

public sealed class ModPayload
{
    public required string RelativePath { get; init; }
    public required byte[] Content { get; init; }
}

public static class ZipImporter
{
    public const long MaxUncompressedBytes = 200L * 1024 * 1024;
    public const int MaxEntries = 5000;

    private static readonly HashSet<string> RootMetadata = new(StringComparer.OrdinalIgnoreCase)
    {
        "manifest.json",
        "icon.png",
        "readme.md",
        "changelog.md"
    };

    public static ImportedMod Read(string zipPath)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("That zip file was not found.", zipPath);

        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name))
            .Select(e => (Entry: e, Path: Normalize(e.FullName)))
            .Where(e => !IsJunk(e.Path))
            .ToList();

        if (entries.Count > MaxEntries)
            throw new InvalidOperationException("That zip has too many files.");

        var prefix = UnwrapPrefix(entries.Select(e => e.Path));
        if (prefix.Length > 0)
        {
            entries = entries
                .Select(e => (e.Entry, Path: e.Path[prefix.Length..]))
                .Where(e => e.Path.Length > 0)
                .ToList();
        }

        string name = "";
        string version = "";
        string description = "";
        var manifest = entries.FirstOrDefault(e => e.Path.Equals("manifest.json", StringComparison.OrdinalIgnoreCase));
        if (manifest.Entry != null)
        {
            var json = Encoding.UTF8.GetString(ReadCapped(manifest.Entry, 1024 * 1024));
            var parsed = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (parsed != null)
            {
                name = (parsed.Name ?? "").Trim();
                version = (parsed.VersionNumber ?? "").Trim();
                description = (parsed.Description ?? "").Trim();
            }
        }

        var author = "";
        var zipStem = Path.GetFileNameWithoutExtension(zipPath);
        var packed = TryParsePackageFileName(zipStem);
        if (packed != null)
        {
            author = packed.Value.Author;
            if (name.Length == 0)
                name = packed.Value.Name;
            if (version.Length == 0)
                version = packed.Value.Version;
        }

        if (name.Length == 0)
            name = zipStem;
        var id = MakeId(author, name);

        var files = new List<ModPayload>();
        long total = 0;
        foreach (var (entry, path) in entries)
        {
            if (RootMetadata.Contains(path))
                continue;
            if (IsUnsafe(path))
                throw new InvalidOperationException("That zip contains an unsafe path.");

            var destination = Destination(id, path);
            if (IsUnsafe(destination) || !destination.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Mods can only add files under BepInEx.");

            var bytes = ReadCapped(entry, MaxUncompressedBytes - total);
            total += bytes.Length;
            files.Add(new ModPayload { RelativePath = destination, Content = bytes });
        }

        if (files.Count == 0)
            throw new InvalidOperationException("That zip has no mod files. It needs a plugin dll, or files under BepInEx.");

        return new ImportedMod
        {
            Id = id,
            Name = DisplayName(name),
            Version = version,
            Author = author,
            Description = description,
            Files = files
        };
    }

    public static string MakeId(string author, string name)
    {
        var raw = author.Length > 0 ? author + "-" + name : name;
        var chars = raw.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_').ToArray();
        var id = new string(chars).Trim('_', '.', '-');
        if (id.Length == 0)
            id = "mod";
        if (id.Length > 80)
            id = id[..80];
        return id;
    }

    public static string DisplayName(string name) => name.Replace('_', ' ').Trim();

    private static string Destination(string id, string path)
    {
        if (path.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
            return "BepInEx/" + path["BepInEx/".Length..];
        if (path.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
            return "BepInEx/plugins/" + path["plugins/".Length..];
        return "BepInEx/plugins/" + id + "/" + path;
    }

    private static string UnwrapPrefix(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Any(p => p.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)))
            return "";

        var tops = list.Select(p => p.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tops.Count != 1)
            return "";

        var prefix = tops[0] + "/";
        if (list.Any(p => p.Equals(prefix + "manifest.json", StringComparison.OrdinalIgnoreCase)))
            return prefix;
        return "";
    }

    private static (string Author, string Name, string Version)? TryParsePackageFileName(string stem)
    {
        var parts = stem.Split('-');
        if (parts.Length < 3)
            return null;
        var version = parts[^1];
        if (!VersionLooksRight(version))
            return null;
        var name = parts[^2];
        var author = string.Join('-', parts[..^2]);
        if (author.Length == 0 || name.Length == 0)
            return null;
        if (!author.All(c => char.IsLetterOrDigit(c) || c == '_') || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
            return null;
        return (author, name, version);
    }

    private static bool VersionLooksRight(string version)
    {
        var pieces = version.Split('.');
        return pieces.Length == 3 && pieces.All(p => p.Length > 0 && p.All(char.IsDigit));
    }

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');

    private static bool IsJunk(string path)
    {
        var name = path.Split('/')[^1];
        return path.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)
            || name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnsafe(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains(':'))
            return true;
        return path.Split('/').Any(p => p is ".." or "." || p.Length == 0);
    }

    private static byte[] ReadCapped(ZipArchiveEntry entry, long budget)
    {
        if (entry.Length >= 0 && entry.Length > budget)
            throw new InvalidOperationException("That zip is larger than 200 MB of mod files.");

        using var stream = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > budget)
                throw new InvalidOperationException("That zip is larger than 200 MB of mod files.");
            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    private sealed class Manifest
    {
        public string? Name { get; set; }
        public string? VersionNumber { get; set; }
        public string? Description { get; set; }
    }
}
