using System.Text.Json;
using System.Text.Json.Serialization;

namespace MagnusCircleMod;

public sealed class ModEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; }
    public List<string> DeployedRelativePaths { get; set; } = [];
}

public sealed class ModLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly List<ModEntry> _mods = [];

    public ModLibrary(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        Load();
    }

    public string Root { get; }

    public string GamePath { get; private set; } = "";

    public string? LoadWarning { get; private set; }

    public IReadOnlyList<ModEntry> Mods => _mods;

    public void SetGamePath(string path)
    {
        path = Path.GetFullPath(path);
        if (!GameLocator.IsGameFolder(path))
            throw new InvalidOperationException("That folder does not contain The Magus Circle.exe.");

        if (string.Equals(path, GamePath, StringComparison.OrdinalIgnoreCase))
            return;

        var previous = GamePath;
        if (!string.IsNullOrEmpty(previous))
        {
            foreach (var mod in _mods.Where(m => m.Enabled))
                Undeploy(previous, mod);
        }

        GamePath = path;
        var failed = new List<string>();
        foreach (var mod in _mods.Where(m => m.Enabled).ToList())
        {
            try
            {
                Deploy(mod);
            }
            catch (Exception ex)
            {
                mod.Enabled = false;
                failed.Add(mod.Name + ": " + ex.Message);
            }
        }

        Save();
        if (failed.Count > 0)
        {
            throw new InvalidOperationException(
                "The game folder was saved, but these mods were turned off because their files could not be copied:"
                + Environment.NewLine + string.Join(Environment.NewLine, failed));
        }
    }

    public ModEntry ImportZip(string zipPath)
    {
        var imported = ZipImporter.Read(zipPath);
        var existing = _mods.FirstOrDefault(m => string.Equals(m.Id, imported.Id, StringComparison.OrdinalIgnoreCase));
        var wasEnabled = existing?.Enabled ?? true;

        var staging = ModFilesFolder(imported.Id + ".incoming");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        foreach (var file in imported.Files)
            WriteUnder(staging, file.RelativePath, file.Content);

        if (existing != null && existing.Enabled && !string.IsNullOrEmpty(GamePath))
            Undeploy(GamePath, existing);

        var modDir = ModFilesFolder(imported.Id);
        if (Directory.Exists(modDir))
            Directory.Delete(modDir, recursive: true);
        Directory.Move(staging, modDir);

        var entry = existing ?? new ModEntry();
        entry.Id = imported.Id;
        entry.Name = imported.Name;
        entry.Version = imported.Version;
        entry.Author = imported.Author;
        entry.Description = imported.Description;
        entry.DeployedRelativePaths = imported.Files.Select(f => f.RelativePath).ToList();
        entry.Enabled = false;
        if (existing == null)
            _mods.Add(entry);
        Save();

        if (!wasEnabled || string.IsNullOrEmpty(GamePath))
            return entry;

        try
        {
            EnsureNoForeignClash(entry);
            Deploy(entry);
            entry.Enabled = true;
            Save();
            return entry;
        }
        catch
        {
            Save();
            throw;
        }
    }

    public void SetEnabled(string id, bool enabled)
    {
        var mod = Require(id);
        if (mod.Enabled == enabled)
            return;

        if (string.IsNullOrEmpty(GamePath))
            throw new InvalidOperationException("Choose the The Magus Circle folder first.");

        if (enabled)
        {
            EnsureNoForeignClash(mod);
            Deploy(mod);
        }
        else
        {
            Undeploy(GamePath, mod);
        }

        mod.Enabled = enabled;
        Save();
    }

    public void Remove(string id)
    {
        var mod = Require(id);
        if (mod.Enabled && !string.IsNullOrEmpty(GamePath))
            Undeploy(GamePath, mod);

        var dir = ModFilesFolder(mod.Id);
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);

        _mods.Remove(mod);
        Save();
    }

    private void Deploy(ModEntry mod)
    {
        if (string.IsNullOrEmpty(GamePath))
            throw new InvalidOperationException("Choose the The Magus Circle folder first.");

        var copied = new List<string>();
        try
        {
            foreach (var relative in mod.DeployedRelativePaths)
            {
                var source = SourceFile(mod.Id, relative);
                var dest = GameFile(GamePath, relative);
                if (!File.Exists(source))
                    throw new FileNotFoundException("A stored mod file is missing.", source);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(source, dest, overwrite: true);
                copied.Add(relative);
            }
        }
        catch
        {
            foreach (var relative in copied)
            {
                var dest = GameFile(GamePath, relative);
                if (File.Exists(dest))
                    File.Delete(dest);
                PruneEmpty(GamePath, dest);
            }

            throw;
        }
    }

    private static void Undeploy(string gamePath, ModEntry mod)
    {
        foreach (var relative in mod.DeployedRelativePaths.ToList())
        {
            var dest = GameFile(gamePath, relative);
            if (File.Exists(dest))
                File.Delete(dest);
            PruneEmpty(gamePath, dest);
        }
    }

    private void EnsureNoForeignClash(ModEntry mod)
    {
        foreach (var relative in mod.DeployedRelativePaths)
        {
            var owner = _mods.FirstOrDefault(m =>
                m.Enabled
                && !string.Equals(m.Id, mod.Id, StringComparison.OrdinalIgnoreCase)
                && m.DeployedRelativePaths.Contains(relative, StringComparer.OrdinalIgnoreCase));
            if (owner != null)
                throw new InvalidOperationException(mod.Name + " wants to write " + relative + ", which " + owner.Name + " already uses.");

            var dest = GameFile(GamePath, relative);
            if (!File.Exists(dest))
                continue;

            var ours = SourceFile(mod.Id, relative);
            if (File.Exists(ours) && FileEquals(ours, dest))
                continue;

            throw new InvalidOperationException("The game already has " + relative + ", and this tool did not put it there.");
        }
    }

    private static bool FileEquals(string a, string b)
    {
        var left = File.ReadAllBytes(a);
        var right = File.ReadAllBytes(b);
        return left.AsSpan().SequenceEqual(right);
    }

    private ModEntry Require(string id)
    {
        return _mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("That mod is not in the list.");
    }

    private string ModFilesFolder(string id) => Path.Combine(Root, "mods", id);

    private static void WriteUnder(string root, string relative, byte[] content)
    {
        var folder = Path.GetFullPath(root);
        var combined = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A mod path escapes its folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(combined)!);
        File.WriteAllBytes(combined, content);
    }

    private string SourceFile(string id, string relative)
    {
        var folder = Path.GetFullPath(ModFilesFolder(id));
        var combined = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        var root = folder + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A mod path escapes its folder.");
        return combined;
    }

    private static string GameFile(string gamePath, string relative)
    {
        var combined = Path.GetFullPath(Path.Combine(gamePath, relative.Replace('/', Path.DirectorySeparatorChar)));
        var bep = Path.GetFullPath(Path.Combine(gamePath, "BepInEx")) + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(bep, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Mods can only be placed inside the game's BepInEx folder.");
        return combined;
    }

    private static void PruneEmpty(string gamePath, string deletedFile)
    {
        var bep = Path.GetFullPath(Path.Combine(gamePath, "BepInEx"));
        var dir = Path.GetDirectoryName(deletedFile);
        while (!string.IsNullOrEmpty(dir)
            && dir.StartsWith(bep, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(dir, bep, StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
                break;
            if (Directory.Exists(dir))
                Directory.Delete(dir);
            dir = Path.GetDirectoryName(dir);
        }
    }

    private void Load()
    {
        var file = LibraryFile();
        if (!File.Exists(file))
            return;

        try
        {
            var stored = JsonSerializer.Deserialize<LibraryFileModel>(File.ReadAllText(file), JsonOptions);
            if (stored == null)
                return;
            GamePath = stored.GamePath ?? "";
            _mods.AddRange(stored.Mods ?? []);
        }
        catch (Exception ex)
        {
            var backup = file + ".bak";
            File.Copy(file, backup, overwrite: true);
            LoadWarning = "The saved mod list could not be read. A copy was kept as library.json.bak. " + ex.Message;
        }
    }

    private void Save()
    {
        var model = new LibraryFileModel
        {
            GamePath = GamePath,
            Mods = _mods
        };
        File.WriteAllText(LibraryFile(), JsonSerializer.Serialize(model, JsonOptions));
    }

    private string LibraryFile() => Path.Combine(Root, "library.json");

    private sealed class LibraryFileModel
    {
        public string? GamePath { get; set; }
        public List<ModEntry>? Mods { get; set; }
    }
}
