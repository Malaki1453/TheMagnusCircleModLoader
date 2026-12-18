using System.Text.Json;
using System.Text.Json.Serialization;

namespace MagnusCircleMod;

public sealed class CatalogMod
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string File { get; set; } = "";
    public string? DownloadUrl { get; set; }
}

public sealed class CatalogDocument
{
    public List<CatalogMod> Mods { get; set; } = [];
}

public sealed class SubmissionPlan
{
    public required CatalogMod Mod { get; init; }
    public required string ZipRepoPath { get; init; }
    public required string CatalogJson { get; init; }
    public required byte[] ZipBytes { get; init; }
}

public static class ModCatalog
{
    public const string Owner = "Malaki1453";
    public const string Repository = "MagnusCircleMods";
    public const string Branch = "main";
    public const string UserAgent = "MagnusCircleMod";
    public const long MaxUploadBytes = 25L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string CatalogUrl(DateTimeOffset now) =>
        $"https://raw.githubusercontent.com/{Owner}/{Repository}/{Branch}/catalog.json?t={now.ToUnixTimeSeconds()}";

    public static string OAuthUrl(DateTimeOffset now) =>
        $"https://raw.githubusercontent.com/{Owner}/{Repository}/{Branch}/oauth.json?t={now.ToUnixTimeSeconds()}";

    public static CatalogDocument Parse(string json)
    {
        if (json.Length > 0 && json[0] == '\uFEFF')
            json = json[1..];
        json = json.Trim();
        if (json.Length == 0)
            return new CatalogDocument();

        CatalogDocument? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<CatalogDocument>(json, JsonOptions);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("The mod catalog could not be read.");
        }

        var document = new CatalogDocument();
        foreach (var mod in parsed?.Mods ?? [])
        {
            if (string.IsNullOrWhiteSpace(mod.Id))
                continue;
            mod.Id = mod.Id.Trim();
            mod.Name = (mod.Name ?? "").Trim();
            mod.Version = (mod.Version ?? "").Trim();
            mod.Author = (mod.Author ?? "").Trim();
            mod.Description = (mod.Description ?? "").Trim();
            mod.File = (mod.File ?? "").Trim();
            var index = document.Mods.FindIndex(existing =>
                string.Equals(existing.Id, mod.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                document.Mods[index] = mod;
            else
                document.Mods.Add(mod);
        }

        return document;
    }

    public static string Serialize(CatalogDocument document)
    {
        var json = JsonSerializer.Serialize(document ?? new CatalogDocument(), JsonOptions);
        return json + Environment.NewLine;
    }

    public static IReadOnlyList<CatalogMod> Search(IEnumerable<CatalogMod> mods, string? query)
    {
        var needle = (query ?? "").Trim();
        IEnumerable<CatalogMod> matches = mods ?? [];
        if (needle.Length > 0)
        {
            matches = matches.Where(mod =>
                Contains(mod.Name, needle)
                || Contains(mod.Description, needle)
                || Contains(mod.Author, needle)
                || Contains(mod.Id, needle));
        }

        return matches
            .OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static CatalogDocument Upsert(CatalogDocument document, CatalogMod mod)
    {
        if (mod == null || !IsSafeId(mod.Id))
            throw new InvalidOperationException("That mod id is not safe to publish.");

        document ??= new CatalogDocument();
        var index = document.Mods.FindIndex(existing =>
            string.Equals(existing.Id, mod.Id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            document.Mods[index] = mod;
        else
            document.Mods.Add(mod);
        return document;
    }

    public static string ResolveDownloadUrl(CatalogMod mod)
    {
        if (!string.IsNullOrWhiteSpace(mod.DownloadUrl))
        {
            if (!Uri.TryCreate(mod.DownloadUrl.Trim(), UriKind.Absolute, out var stated))
                throw new InvalidOperationException("That download link is not on GitHub.");
            EnsureDownloadUrl(stated);
            return stated.ToString();
        }

        var file = NormalizeRepoFile(mod.File);
        return $"https://github.com/{Owner}/{Repository}/raw/refs/heads/{Branch}/{file}";
    }

    public static void EnsureDownloadUrl(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
            throw new InvalidOperationException("That download link is not on GitHub.");

        var host = uri.IdnHost;
        var allowed = host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        if (!allowed)
            throw new InvalidOperationException("That download link is not on GitHub.");
    }

    public static string ReadClientId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return "";
            if (doc.RootElement.TryGetProperty("clientId", out var id) || doc.RootElement.TryGetProperty("client_id", out id))
                return id.ValueKind == JsonValueKind.String ? (id.GetString() ?? "").Trim() : "";
            return "";
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("GitHub sign-in settings could not be read.");
        }
    }

    public static bool IsSafeId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 80 || id.Contains("..", StringComparison.Ordinal))
            return false;
        if (!char.IsLetterOrDigit(id[0]))
            return false;
        return id.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.');
    }

    public static string SanitizeVersion(string? version)
    {
        var trimmed = (version ?? "").Trim();
        if (trimmed.Length == 0)
            return "0";

        var chars = trimmed.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_').ToArray();
        var safe = new string(chars).Trim('.', '_', '-');
        if (safe.Length == 0 || safe.Contains("..", StringComparison.Ordinal))
            return "0";
        if (safe.Length > 40)
            safe = safe[..40].Trim('.', '_', '-');
        return safe.Length == 0 ? "0" : safe;
    }

    public static string ZipRepoPath(string id, string version)
    {
        if (!IsSafeId(id))
            throw new InvalidOperationException("That mod id is not safe to publish.");
        return "mods/" + id + "-" + SanitizeVersion(version) + ".zip";
    }

    public static string SubmissionBranch(string id, string version)
    {
        var file = ZipRepoPath(id, version);
        return "submit/" + file["mods/".Length..^".zip".Length];
    }

    public static string PullRequestTitle(CatalogMod mod)
    {
        var name = OneLine(mod.Name);
        if (name.Length == 0)
            name = mod.Id;
        var version = OneLine(string.IsNullOrWhiteSpace(mod.Version) ? "0" : mod.Version);
        return "Submit mod: " + name + " " + version;
    }

    public static string PullRequestBody(SubmissionPlan plan)
    {
        var description = plan.Mod.Description.Length == 0 ? "No description." : plan.Mod.Description.Trim();
        return description + Environment.NewLine + Environment.NewLine
            + "This mod stays unpublished until this pull request is merged." + Environment.NewLine
            + "Zip: " + plan.ZipRepoPath + Environment.NewLine;
    }

    public static void EnsureUploadSize(long length)
    {
        if (length <= 0)
            throw new InvalidOperationException("That zip is empty.");
        if (length > MaxUploadBytes)
            throw new InvalidOperationException("That zip is larger than 25 MB, so it cannot be uploaded.");
    }

    public static SubmissionPlan CreateSubmission(string zipPath, string catalogJson)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new FileNotFoundException("That zip file was not found.", zipPath);

        var length = new FileInfo(zipPath).Length;
        EnsureUploadSize(length);

        var imported = ZipImporter.Read(zipPath);
        var version = SanitizeVersion(imported.Version);
        var file = ZipRepoPath(imported.Id, version);
        var mod = new CatalogMod
        {
            Id = imported.Id,
            Name = Clip(imported.Name.Length == 0 ? imported.Id : imported.Name, 120),
            Version = version,
            Author = Clip(imported.Author, 80),
            Description = Clip(imported.Description, 2000),
            File = file
        };

        var document = Upsert(Parse(catalogJson), mod);
        return new SubmissionPlan
        {
            Mod = mod,
            ZipRepoPath = file,
            CatalogJson = Serialize(document),
            ZipBytes = File.ReadAllBytes(zipPath)
        };
    }

    public static string NormalizeRepoFile(string? file)
    {
        var cleaned = (file ?? "").Replace('\\', '/').Trim().TrimStart('/');
        if (cleaned.Length == 0 || cleaned.Contains(':') || cleaned.Contains('?') || cleaned.Contains('#') || cleaned.Contains('\\'))
            throw new InvalidOperationException("That catalog file path is not safe.");

        var parts = cleaned.Split('/');
        if (parts.Any(part => part.Length == 0 || part == "." || part == ".."))
            throw new InvalidOperationException("That catalog file path is not safe.");
        return string.Join('/', parts);
    }

    private static bool Contains(string? value, string needle) =>
        (value ?? "").Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static string OneLine(string? value)
    {
        var text = (value ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 120 ? text : text[..120].Trim();
    }

    private static string Clip(string? value, int max)
    {
        var text = OneLine(value);
        return text.Length <= max ? text : text[..max].Trim();
    }
}
