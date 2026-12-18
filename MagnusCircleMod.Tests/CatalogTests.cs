using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using MagnusCircleMod;
using Xunit;

namespace MagnusCircleMod.Tests;

public class CatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcm-cat-" + Guid.NewGuid().ToString("N"));

    public CatalogTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Search_matches_name_description_author_and_id()
    {
        var mods = new[]
        {
            Mod("quiet-one", "Quiet", "1.0.0", "Ada", "Hushes the rain."),
            Mod("Malaki-Spark", "Spark", "1.2.0", "Malaki", "Adds a spark.")
        };

        Assert.Equal("Spark", ModCatalog.Search(mods, "SPARK").Single().Name);
        Assert.Equal("Spark", ModCatalog.Search(mods, "adds a").Single().Name);
        Assert.Equal("Spark", ModCatalog.Search(mods, "malaki").Single().Name);
        Assert.Equal("Quiet", ModCatalog.Search(mods, "quiet-one").Single().Name);
    }

    [Fact]
    public void Empty_search_lists_every_mod_in_name_order()
    {
        var mods = new[]
        {
            Mod("b", "Spark", "1.0.0", "Malaki", ""),
            Mod("a", "Quiet", "1.0.0", "Ada", "")
        };

        var names = ModCatalog.Search(mods, "  ").Select(mod => mod.Name).ToArray();
        Assert.Equal(new[] { "Quiet", "Spark" }, names);
    }

    [Fact]
    public void Upsert_replaces_the_same_id()
    {
        var document = ModCatalog.Upsert(new CatalogDocument(), Mod("Malaki-Spark", "Spark", "1.0.0", "Malaki", "Old"));
        ModCatalog.Upsert(document, Mod("malaki-spark", "Spark", "1.2.0", "Malaki", "New"));

        var only = Assert.Single(document.Mods);
        Assert.Equal("1.2.0", only.Version);
        Assert.Equal("New", only.Description);
    }

    [Fact]
    public void Raw_url_points_at_the_catalog_file()
    {
        var url = ModCatalog.ResolveDownloadUrl(Mod("Spark", "Spark", "1.0.0", "", "", "mods/Spark-1.0.0.zip"));
        Assert.Equal(
            "https://github.com/Malaki1453/MagnusCircleMods/raw/refs/heads/main/mods/Spark-1.0.0.zip",
            url);
    }

    [Fact]
    public void Explicit_github_download_url_is_kept()
    {
        var mod = Mod("Spark", "Spark", "1.0.0", "", "", "mods/Spark-1.0.0.zip");
        mod.DownloadUrl = "https://github.com/Malaki1453/MagnusCircleMods/raw/refs/heads/main/mods/other.zip";
        Assert.Equal(mod.DownloadUrl, ModCatalog.ResolveDownloadUrl(mod));
    }

    [Fact]
    public void Off_github_download_url_is_rejected()
    {
        var mod = Mod("Spark", "Spark", "1.0.0", "", "");
        mod.DownloadUrl = "http://example.com/mod.zip";
        var error = Assert.Throws<InvalidOperationException>(() => ModCatalog.ResolveDownloadUrl(mod));
        Assert.Contains("GitHub", error.Message);
    }

    [Fact]
    public void Catalog_file_paths_cannot_leave_the_repo()
    {
        var mod = Mod("Spark", "Spark", "1.0.0", "", "", "mods/../../secret.zip");
        Assert.Throws<InvalidOperationException>(() => ModCatalog.ResolveDownloadUrl(mod));
    }

    [Fact]
    public void Submission_records_the_zip_path_and_catalog_entry()
    {
        var zip = SampleZip();
        var existing = """
            {
              "mods": [
                {
                  "id": "Ada-Quiet",
                  "name": "Quiet",
                  "version": "1.0.0",
                  "author": "Ada",
                  "description": "Hushes the rain.",
                  "file": "mods/Ada-Quiet-1.0.0.zip"
                }
              ]
            }
            """;

        var plan = ModCatalog.CreateSubmission(zip, existing);
        var catalog = ModCatalog.Parse(plan.CatalogJson);

        Assert.Equal("mods/Malaki-Spark-1.2.0.zip", plan.ZipRepoPath);
        Assert.Equal("Submit mod: Spark 1.2.0", ModCatalog.PullRequestTitle(plan.Mod));
        Assert.Equal(2, catalog.Mods.Count);
        var spark = catalog.Mods.Single(mod => mod.Id == "Malaki-Spark");
        Assert.Equal("mods/Malaki-Spark-1.2.0.zip", spark.File);
        Assert.Equal("Adds a spark.", spark.Description);
        Assert.Contains("Ada-Quiet", catalog.Mods.Select(mod => mod.Id));
    }

    [Fact]
    public void Unsafe_ids_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => ModCatalog.ZipRepoPath("../escape", "1.0.0"));
        Assert.Throws<InvalidOperationException>(() => ModCatalog.ZipRepoPath("a/b", "1.0.0"));
        Assert.Throws<InvalidOperationException>(() => ModCatalog.ZipRepoPath("a..b", "1.0.0"));
        Assert.Equal("mods/Spark-1.0.0.zip", ModCatalog.ZipRepoPath("Spark", "1.0.0"));
        Assert.Equal("mods/Spark-etc.zip", ModCatalog.ZipRepoPath("Spark", "../../etc"));
        Assert.Equal("0", ModCatalog.SanitizeVersion(".."));
    }

    [Fact]
    public void Upload_limit_rejects_a_zip_over_25_mb()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ModCatalog.EnsureUploadSize(ModCatalog.MaxUploadBytes + 1));
        Assert.Contains("25 MB", error.Message);
    }

    [Fact]
    public void Empty_client_id_is_blank_sign_in()
    {
        Assert.Equal("", ModCatalog.ReadClientId("""{"clientId":""}"""));
        Assert.Equal("abc", ModCatalog.ReadClientId("""{"client_id":"abc"}"""));
    }

    [Fact]
    public void Auth_store_round_trips_the_token()
    {
        GitHubAuthStore.Save(_root, new GitHubAuth { Token = "gho_test", Login = "Malaki1453" });
        var loaded = GitHubAuthStore.Load(_root);
        Assert.NotNull(loaded);
        Assert.Equal("gho_test", loaded.Token);
        Assert.Equal("Malaki1453", loaded.Login);
        GitHubAuthStore.Clear(_root);
        Assert.Null(GitHubAuthStore.Load(_root));
        File.WriteAllText(GitHubAuthStore.FilePath(_root), "{");
        Assert.Null(GitHubAuthStore.Load(_root));
    }

    [Fact]
    public async Task Device_sign_in_opens_the_github_code_page()
    {
        var handler = new RouteHandler((_, path, _, _) =>
        {
            Assert.Contains("/login/device/code", path);
            return Json("{\"device_code\":\"dev\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://github.com/login/device\",\"expires_in\":900,\"interval\":5}");
        });
        using var github = new GitHubCatalog(handler);
        var start = await github.StartDeviceLoginAsync("Ov23liQXDYIbbqnH7crm", CancellationToken.None);

        Assert.Equal("ABCD-1234", start.UserCode);
        Assert.Equal("https://github.com/login/device", start.VerificationUri);
        Assert.StartsWith("https://github.com/login/device?", start.OpenUri);
        Assert.Contains("user_code=ABCD-1234", start.OpenUri);
    }

    [Fact]
    public async Task Download_saves_the_github_zip()
    {
        var handler = new RouteHandler((_, _, _, request) =>
        {
            Assert.Equal("MagnusCircleMod", request.Headers.UserAgent.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([1, 2, 3, 4])
            };
        });
        var dest = Path.Combine(_root, "out.zip");
        using var github = new GitHubCatalog(handler);
        await github.DownloadToAsync(Mod("Spark", "Spark", "1.0.0", "", "", "mods/Spark-1.0.0.zip"), dest, CancellationToken.None);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(dest));
        Assert.Contains("/Malaki1453/MagnusCircleMods/raw/refs/heads/main/mods/Spark-1.0.0.zip", handler.Calls[0].Path);
    }

    [Fact]
    public async Task Submit_opens_a_pull_request_on_a_branch()
    {
        var plan = ModCatalog.CreateSubmission(SampleZip(), """{"mods":[]}""");
        var handler = new RouteHandler((method, path, body, _) => Script(method, path, body, push: true, login: "Malaki1453"));
        using var github = new GitHubCatalog(handler);

        var pull = await github.SubmitAsync("test-token", "Malaki1453", plan, CancellationToken.None);

        Assert.Equal(7, pull.Number);
        Assert.DoesNotContain(handler.Calls, call => call.Method == "PATCH");
        Assert.DoesNotContain(handler.Calls, call => call.Path.Contains("/git/refs/heads/main", StringComparison.Ordinal));
        var pulls = handler.Calls.Single(call => call.Method == "POST" && call.Path.EndsWith("/pulls", StringComparison.Ordinal));
        using var pullJson = JsonDocument.Parse(pulls.Body);
        Assert.Equal("Submit mod: Spark 1.2.0", pullJson.RootElement.GetProperty("title").GetString());
        Assert.Equal("main", pullJson.RootElement.GetProperty("base").GetString());
        Assert.Equal("submit/Malaki-Spark-1.2.0", pullJson.RootElement.GetProperty("head").GetString());

        var tree = handler.Calls.Single(call => call.Path.EndsWith("/git/trees", StringComparison.Ordinal));
        Assert.Contains("mods/Malaki-Spark-1.2.0.zip", tree.Body);
        Assert.Contains("catalog.json", tree.Body);
        var commit = handler.Calls.Single(call => call.Path.EndsWith("/git/commits", StringComparison.Ordinal));
        Assert.Contains("abc111", commit.Body);

        var catalogBlob = DecodeBlob(handler.Calls.First(call => call.Path.EndsWith("/git/blobs", StringComparison.Ordinal)).Body);
        var published = ModCatalog.Parse(Encoding.UTF8.GetString(catalogBlob));
        Assert.Contains(published.Mods, mod => mod.Id == "Malaki-Spark");
        Assert.Equal("Bearer test-token", handler.Calls[0].Authorization);
    }

    [Fact]
    public async Task Submit_from_a_fork_does_not_write_to_main()
    {
        var plan = ModCatalog.CreateSubmission(SampleZip(), """{"mods":[]}""");
        var handler = new RouteHandler((method, path, body, _) => Script(method, path, body, push: false, login: "Other"));
        using var github = new GitHubCatalog(handler);

        await github.SubmitAsync("test-token", "Other", plan, CancellationToken.None);

        Assert.DoesNotContain(handler.Calls, call => call.Path.Contains("/repos/Malaki1453/MagnusCircleMods/git/", StringComparison.Ordinal));
        Assert.Contains(handler.Calls, call => call.Method == "POST" && call.Path.EndsWith("/repos/Other/MagnusCircleMods/merge-upstream", StringComparison.Ordinal));
        var pulls = handler.Calls.Single(call => call.Method == "POST" && call.Path.Contains("/repos/Malaki1453/MagnusCircleMods/pulls", StringComparison.Ordinal));
        using var pullJson = JsonDocument.Parse(pulls.Body);
        Assert.Equal("Other:submit/Malaki-Spark-1.2.0", pullJson.RootElement.GetProperty("head").GetString());
        Assert.Equal("main", pullJson.RootElement.GetProperty("base").GetString());
    }

    private string SampleZip()
    {
        var zip = Path.Combine(_root, "Malaki-Spark-1.2.0.zip");
        if (File.Exists(zip))
            return zip;

        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        Write(archive, "manifest.json", """{"name":"Spark","version_number":"1.2.0","description":"Adds a spark."}"""u8.ToArray());
        Write(archive, "BepInEx/plugins/Malaki-Spark/Spark.dll", [7, 7, 7]);
        return zip;
    }

    private static void Write(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static CatalogMod Mod(string id, string name, string version, string author, string description, string? file = null) =>
        new()
        {
            Id = id,
            Name = name,
            Version = version,
            Author = author,
            Description = description,
            File = file ?? "mods/" + id + "-" + version + ".zip"
        };

    private static HttpResponseMessage Script(string method, string path, string body, bool push, string login)
    {
        var owner = push ? "Malaki1453" : login;
        var flag = push ? "true" : "false";
        if (method == "GET" && path == "/repos/Malaki1453/MagnusCircleMods")
            return Json("{\"permissions\":{\"push\":" + flag + ",\"admin\":" + flag + "},\"default_branch\":\"main\"}");

        if (!push && method == "GET" && path == "/repos/" + login + "/MagnusCircleMods")
            return Json("{\"permissions\":{\"push\":true,\"admin\":true}}");

        if (!push && method == "POST" && path.EndsWith("/merge-upstream", StringComparison.Ordinal))
            return Json("{\"message\":\"Successfully fetched and fast-forwarded from upstream.\"}");

        if (method == "GET" && path == "/repos/" + owner + "/MagnusCircleMods/commits/main")
            return Json("{\"sha\":\"abc111\",\"commit\":{\"tree\":{\"sha\":\"tree111\"}}}");

        if (method == "GET" && path.Contains("/git/ref/heads/submit/", StringComparison.Ordinal))
            return Json("{\"message\":\"Not Found\"}", HttpStatusCode.NotFound);

        if (method == "POST" && path.EndsWith("/git/blobs", StringComparison.Ordinal))
            return Json("{\"sha\":\"blob" + Guid.NewGuid().ToString("N")[..8] + "\"}");

        if (method == "POST" && path.EndsWith("/git/trees", StringComparison.Ordinal))
            return Json("{\"sha\":\"tree222\"}");

        if (method == "POST" && path.EndsWith("/git/commits", StringComparison.Ordinal))
            return Json("{\"sha\":\"commit222\"}");

        if (method == "POST" && path.EndsWith("/git/refs", StringComparison.Ordinal))
            return Json("{\"ref\":\"refs/heads/submit/Malaki-Spark-1.2.0\",\"object\":{\"sha\":\"commit222\"}}", HttpStatusCode.Created);

        if (method == "POST" && path.EndsWith("/pulls", StringComparison.Ordinal))
            return Json("{\"number\":7,\"html_url\":\"https://github.com/Malaki1453/MagnusCircleMods/pull/7\"}");

        return Json("{\"message\":" + JsonSerializer.Serialize("unexpected " + method + " " + path + " " + body.Length) + "}", HttpStatusCode.BadRequest);
    }

    private static byte[] DecodeBlob(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var content = doc.RootElement.GetProperty("content").GetString() ?? "";
        return Convert.FromBase64String(content);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class RouteHandler : HttpMessageHandler
    {
        private readonly Func<string, string, string, HttpRequestMessage, HttpResponseMessage> _route;

        public RouteHandler(Func<string, string, string, HttpRequestMessage, HttpResponseMessage> route)
        {
            _route = route;
        }

        public List<ApiCall> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri?.PathAndQuery ?? "";
            Calls.Add(new ApiCall(request.Method.Method, path, body, request.Headers.Authorization?.ToString()));
            return _route(request.Method.Method, path, body, request);
        }
    }

    private sealed record ApiCall(string Method, string Path, string Body, string? Authorization);
}
