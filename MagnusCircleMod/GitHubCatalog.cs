using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MagnusCircleMod;

public sealed class GitHubAuth
{
    public string Token { get; set; } = "";
    public string Login { get; set; } = "";
}

public static class GitHubAuthStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string FilePath(string directory) => Path.Combine(directory, "github-auth.json");

    public static GitHubAuth? Load(string directory)
    {
        var path = FilePath(directory);
        if (!File.Exists(path))
            return null;

        try
        {
            var auth = JsonSerializer.Deserialize<GitHubAuth>(File.ReadAllText(path), JsonOptions);
            if (auth == null || string.IsNullOrWhiteSpace(auth.Token) || string.IsNullOrWhiteSpace(auth.Login))
                return null;
            auth.Token = auth.Token.Trim();
            auth.Login = auth.Login.Trim();
            return auth;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    public static void Save(string directory, GitHubAuth auth)
    {
        if (string.IsNullOrWhiteSpace(auth.Token) || string.IsNullOrWhiteSpace(auth.Login))
            throw new InvalidOperationException("GitHub did not return an account.");
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(new GitHubAuth
        {
            Token = auth.Token.Trim(),
            Login = auth.Login.Trim()
        }, JsonOptions);
        File.WriteAllText(FilePath(directory), json + Environment.NewLine);
    }

    public static void Clear(string directory)
    {
        var path = FilePath(directory);
        if (File.Exists(path))
            File.Delete(path);
    }
}

public sealed class GitHubAuthException : InvalidOperationException
{
    public GitHubAuthException(string message) : base(message)
    {
    }
}

public sealed record DeviceStart(string DeviceCode, string UserCode, string VerificationUri, int IntervalSeconds, int ExpiresInSeconds, string OpenUri);

public sealed record DevicePoll(string? AccessToken, string? Error, int? IntervalSeconds);

public sealed record OpenSubmission(int Number, string Title, string Author, string Branch);

public sealed record PullRequestLink(int Number, string Url);

public sealed class GitHubCatalog : IDisposable
{
    private readonly HttpClient _http;

    public GitHubCatalog()
        : this(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true))
    {
    }

    public GitHubCatalog(HttpMessageHandler handler)
        : this(new HttpClient(handler, disposeHandler: false))
    {
    }

    private GitHubCatalog(HttpClient http)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromMinutes(2);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(ModCatalog.UserAgent);
    }

    public async Task<CatalogDocument> GetCatalogAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ModCatalog.CatalogUrl(DateTimeOffset.UtcNow));
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("The mod catalog is not online yet.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("The mod catalog could not be downloaded.");
        return ModCatalog.Parse(body);
    }

    public async Task<string> GetClientIdAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ModCatalog.OAuthUrl(DateTimeOffset.UtcNow));
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "";
        var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("GitHub sign-in settings could not be downloaded.");
        return ModCatalog.ReadClientId(body);
    }

    public async Task DownloadToAsync(CatalogMod mod, string destinationPath, CancellationToken cancellationToken)
    {
        var current = new Uri(ModCatalog.ResolveDownloadUrl(mod));
        for (var hop = 0; hop < 5; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (IsRedirect(response.StatusCode))
            {
                var next = response.Headers.Location ?? throw new InvalidOperationException("That download link redirected nowhere.");
                if (!next.IsAbsoluteUri)
                    next = new Uri(current, next);
                ModCatalog.EnsureDownloadUrl(next);
                current = next;
                continue;
            }

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("That mod could not be downloaded (" + (int)response.StatusCode + ").");

            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > ZipImporter.MaxUncompressedBytes)
                    throw new InvalidOperationException("That mod is larger than 200 MB.");
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        throw new InvalidOperationException("That download link redirected too many times.");
    }

    public async Task<DeviceStart> StartDeviceLoginAsync(string clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("GitHub sign-in is not set up yet. Search and download still work.");

        var result = await PostFormAsync(
            "https://github.com/login/device/code",
            new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(),
                ["scope"] = "public_repo"
            },
            cancellationToken).ConfigureAwait(false);

        using var doc = RequireOk(result);
        var device = Text(doc.RootElement, "device_code");
        var userCode = Text(doc.RootElement, "user_code");
        var uri = Text(doc.RootElement, "verification_uri");
        var complete = Text(doc.RootElement, "verification_uri_complete");
        var interval = Number(doc.RootElement, "interval", 5);
        var expires = Number(doc.RootElement, "expires_in", 900);
        if (device.Length == 0 || userCode.Length == 0 || !IsGitHubHttps(uri, out var page))
            throw new InvalidOperationException("GitHub did not start sign-in.");

        string openUri;
        if (IsGitHubHttps(complete, out var filledIn))
            openUri = filledIn.ToString();
        else
        {
            var builder = new UriBuilder(page);
            var code = "user_code=" + Uri.EscapeDataString(userCode);
            var existing = page.Query.TrimStart('?');
            builder.Query = existing.Length == 0 ? code : existing + "&" + code;
            openUri = builder.Uri.ToString();
        }

        return new DeviceStart(device, userCode, page.GetLeftPart(UriPartial.Path), Math.Max(1, interval), Math.Max(30, expires), openUri);
    }

    public async Task<DevicePoll> PollDeviceLoginAsync(string clientId, string deviceCode, CancellationToken cancellationToken)
    {
        var result = await PostFormAsync(
            "https://github.com/login/oauth/access_token",
            new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(),
                ["device_code"] = deviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            },
            cancellationToken).ConfigureAwait(false);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(result.Body) ? "{}" : result.Body);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("GitHub sent an unexpected sign-in response.");
        }

        using (doc)
        {
            var token = Text(doc.RootElement, "access_token");
            if (token.Length > 0)
                return new DevicePoll(token, null, null);

            var error = Text(doc.RootElement, "error");
            int? interval = doc.RootElement.TryGetProperty("interval", out var intervalValue) && intervalValue.TryGetInt32(out var seconds)
                ? seconds
                : null;
            if (error.Length == 0)
                throw new InvalidOperationException(ErrorMessage(result));
            return new DevicePoll(null, error, interval);
        }
    }

    public async Task<GitHubAuth> IdentifyAsync(string token, CancellationToken cancellationToken)
    {
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Get, "https://api.github.com/user", token), cancellationToken).ConfigureAwait(false));
        var login = Text(doc.RootElement, "login");
        if (login.Length == 0)
            throw new InvalidOperationException("GitHub did not return an account name.");
        return new GitHubAuth { Token = token, Login = login };
    }

    public async Task<bool> CanReviewAsync(string token, string login, CancellationToken cancellationToken)
    {
        var repo = await GetRepoAsync(token, ModCatalog.Owner, ModCatalog.Repository, cancellationToken).ConfigureAwait(false);
        return repo.Push || repo.Admin || string.Equals(login, ModCatalog.Owner, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<PullRequestLink> SubmitAsync(string token, string login, SubmissionPlan plan, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Sign in with GitHub before uploading.");
        if (string.IsNullOrWhiteSpace(login))
            throw new InvalidOperationException("GitHub did not return an account name.");

        // A submission is a branch plus a pull request. main changes only when that request is merged.
        ModCatalog.EnsureUploadSize(plan.ZipBytes.LongLength);
        var expectedPath = ModCatalog.ZipRepoPath(plan.Mod.Id, plan.Mod.Version);
        if (!string.Equals(plan.ZipRepoPath, expectedPath, StringComparison.Ordinal))
            throw new InvalidOperationException("That mod zip path does not match its id.");

        var published = ModCatalog.Parse(plan.CatalogJson);
        var entry = published.Mods.FirstOrDefault(mod => string.Equals(mod.Id, plan.Mod.Id, StringComparison.OrdinalIgnoreCase));
        if (entry == null || !string.Equals(ModCatalog.NormalizeRepoFile(entry.File), expectedPath, StringComparison.Ordinal))
            throw new InvalidOperationException("The catalog entry does not match the zip being submitted.");

        var repo = await GetRepoAsync(token, ModCatalog.Owner, ModCatalog.Repository, cancellationToken).ConfigureAwait(false);
        var canPush = repo.Push || repo.Admin;
        var targetOwner = canPush ? ModCatalog.Owner : login.Trim();
        if (!canPush)
        {
            await EnsureForkAsync(token, targetOwner, cancellationToken).ConfigureAwait(false);
            await MergeUpstreamAsync(token, targetOwner, cancellationToken).ConfigureAwait(false);
        }

        var head = await GetCommitAsync(token, targetOwner, ModCatalog.Branch, cancellationToken).ConfigureAwait(false);
        var catalogBlob = await CreateBlobAsync(token, targetOwner, Encoding.UTF8.GetBytes(plan.CatalogJson), cancellationToken).ConfigureAwait(false);
        var zipBlob = await CreateBlobAsync(token, targetOwner, plan.ZipBytes, cancellationToken).ConfigureAwait(false);
        var tree = await CreateTreeAsync(token, targetOwner, head.TreeSha, expectedPath, zipBlob, catalogBlob, cancellationToken).ConfigureAwait(false);
        var title = ModCatalog.PullRequestTitle(plan.Mod);
        var commit = await CreateCommitAsync(token, targetOwner, title, tree, head.CommitSha, cancellationToken).ConfigureAwait(false);
        var branch = await CreateSubmissionBranchAsync(token, targetOwner, ModCatalog.SubmissionBranch(plan.Mod.Id, plan.Mod.Version), commit, cancellationToken).ConfigureAwait(false);
        var pullHead = canPush ? branch : targetOwner + ":" + branch;
        return await OpenPullRequestAsync(token, pullHead, title, ModCatalog.PullRequestBody(plan), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OpenSubmission>> ListSubmissionsAsync(string token, CancellationToken cancellationToken)
    {
        var url = $"https://api.github.com/repos/{ModCatalog.Owner}/{ModCatalog.Repository}/pulls?state=open&per_page=50";
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Get, url, token), cancellationToken).ConfigureAwait(false));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("GitHub sent an unexpected list of submissions.");

        var list = new List<OpenSubmission>();
        foreach (var pull in doc.RootElement.EnumerateArray())
        {
            var branch = pull.TryGetProperty("head", out var head) ? Text(head, "ref") : "";
            if (!branch.StartsWith("submit/", StringComparison.Ordinal))
                continue;
            var number = pull.TryGetProperty("number", out var numberValue) && numberValue.TryGetInt32(out var parsed) ? parsed : 0;
            if (number <= 0)
                continue;
            var author = pull.TryGetProperty("user", out var user) ? Text(user, "login") : "";
            list.Add(new OpenSubmission(number, Text(pull, "title"), author, branch));
        }

        return list;
    }

    public async Task MergeAsync(string token, int number, CancellationToken cancellationToken)
    {
        if (number <= 0)
            throw new InvalidOperationException("That submission could not be found.");

        var url = $"https://api.github.com/repos/{ModCatalog.Owner}/{ModCatalog.Repository}/pulls/{number}/merge";
        var result = await SendAsync(Api(HttpMethod.Put, url, token, "{\"merge_method\":\"merge\"}"), cancellationToken).ConfigureAwait(false);
        using var doc = RequireOk(result);
        if (doc.RootElement.TryGetProperty("merged", out var merged) && merged.ValueKind == JsonValueKind.False)
        {
            var message = Text(doc.RootElement, "message");
            throw new InvalidOperationException(message.Length == 0 ? "GitHub did not accept that submission." : message);
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<RepoAccess> GetRepoAsync(string token, string owner, string repo, CancellationToken cancellationToken)
    {
        var result = await SendAsync(Api(HttpMethod.Get, RepoUrl(owner, repo), token), cancellationToken).ConfigureAwait(false);
        if (result.Status == 404)
            throw new InvalidOperationException("The mod catalog is not online yet.");
        using var doc = RequireOk(result);
        var push = false;
        var admin = false;
        if (doc.RootElement.TryGetProperty("permissions", out var permissions))
        {
            push = Flag(permissions, "push");
            admin = Flag(permissions, "admin");
        }

        return new RepoAccess(push, admin);
    }

    private async Task EnsureForkAsync(string token, string login, CancellationToken cancellationToken)
    {
        var existing = await SendAsync(Api(HttpMethod.Get, RepoUrl(login, ModCatalog.Repository), token), cancellationToken).ConfigureAwait(false);
        if (existing.Status == 200)
            return;
        if (existing.Status != 404)
            throw new InvalidOperationException(ErrorMessage(existing));

        var created = await SendAsync(
            Api(HttpMethod.Post, RepoUrl(ModCatalog.Owner, ModCatalog.Repository) + "/forks", token, "{\"default_branch_only\":true}"),
            cancellationToken).ConfigureAwait(false);
        if (created.Status is not (200 or 202))
            throw new InvalidOperationException(ErrorMessage(created));

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var check = await SendAsync(Api(HttpMethod.Get, RepoUrl(login, ModCatalog.Repository), token), cancellationToken).ConfigureAwait(false);
            if (check.Status == 200)
                return;
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }

        throw new InvalidOperationException("GitHub is still creating the fork. Try the upload again in a moment.");
    }

    private async Task MergeUpstreamAsync(string token, string login, CancellationToken cancellationToken)
    {
        var result = await SendAsync(
            Api(HttpMethod.Post, RepoUrl(login, ModCatalog.Repository) + "/merge-upstream", token, "{\"branch\":\"main\"}"),
            cancellationToken).ConfigureAwait(false);
        if (result.Status is < 200 or >= 300)
            throw new InvalidOperationException(ErrorMessage(result));
    }

    private async Task<CommitHead> GetCommitAsync(string token, string owner, string branch, CancellationToken cancellationToken)
    {
        var url = RepoUrl(owner, ModCatalog.Repository) + "/commits/" + Uri.EscapeDataString(branch);
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Get, url, token), cancellationToken).ConfigureAwait(false));
        var sha = Text(doc.RootElement, "sha");
        var tree = doc.RootElement.TryGetProperty("commit", out var commit) && commit.TryGetProperty("tree", out var treeElement)
            ? Text(treeElement, "sha")
            : "";
        if (sha.Length == 0 || tree.Length == 0)
            throw new InvalidOperationException("GitHub did not return the catalog branch.");
        return new CommitHead(sha, tree);
    }

    private async Task<string> CreateBlobAsync(string token, string owner, byte[] bytes, CancellationToken cancellationToken)
    {
        var json = "{\"content\":" + Quote(Convert.ToBase64String(bytes)) + ",\"encoding\":\"base64\"}";
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Post, RepoUrl(owner, ModCatalog.Repository) + "/git/blobs", token, json), cancellationToken).ConfigureAwait(false));
        var sha = Text(doc.RootElement, "sha");
        if (sha.Length == 0)
            throw new InvalidOperationException("GitHub did not store the mod file.");
        return sha;
    }

    private async Task<string> CreateTreeAsync(string token, string owner, string baseTree, string zipPath, string zipBlob, string catalogBlob, CancellationToken cancellationToken)
    {
        var json = "{\"base_tree\":" + Quote(baseTree) + ",\"tree\":["
            + "{\"path\":" + Quote("catalog.json") + ",\"mode\":\"100644\",\"type\":\"blob\",\"sha\":" + Quote(catalogBlob) + "},"
            + "{\"path\":" + Quote(zipPath) + ",\"mode\":\"100644\",\"type\":\"blob\",\"sha\":" + Quote(zipBlob) + "}"
            + "]}";
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Post, RepoUrl(owner, ModCatalog.Repository) + "/git/trees", token, json), cancellationToken).ConfigureAwait(false));
        var sha = Text(doc.RootElement, "sha");
        if (sha.Length == 0)
            throw new InvalidOperationException("GitHub did not store the submission.");
        return sha;
    }

    private async Task<string> CreateCommitAsync(string token, string owner, string message, string tree, string parent, CancellationToken cancellationToken)
    {
        var json = "{\"message\":" + Quote(message) + ",\"tree\":" + Quote(tree) + ",\"parents\":[" + Quote(parent) + "]}";
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Post, RepoUrl(owner, ModCatalog.Repository) + "/git/commits", token, json), cancellationToken).ConfigureAwait(false));
        var sha = Text(doc.RootElement, "sha");
        if (sha.Length == 0)
            throw new InvalidOperationException("GitHub did not create the submission commit.");
        return sha;
    }

    private async Task<string> CreateSubmissionBranchAsync(string token, string owner, string branch, string commitSha, CancellationToken cancellationToken)
    {
        var candidate = branch;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0)
                candidate = branch + "-" + Convert.ToHexString(Guid.NewGuid().ToByteArray()[..2]).ToLowerInvariant();

            var probe = RepoUrl(owner, ModCatalog.Repository) + "/git/ref/heads/" + candidate;
            var existing = await SendAsync(Api(HttpMethod.Get, probe, token), cancellationToken).ConfigureAwait(false);
            if (existing.Status == 200)
                continue;
            if (existing.Status != 404)
                throw new InvalidOperationException(ErrorMessage(existing));

            var json = "{\"ref\":" + Quote("refs/heads/" + candidate) + ",\"sha\":" + Quote(commitSha) + "}";
            var created = await SendAsync(Api(HttpMethod.Post, RepoUrl(owner, ModCatalog.Repository) + "/git/refs", token, json), cancellationToken).ConfigureAwait(false);
            if (created.Status is 200 or 201)
                return candidate;
            if (created.Status == 422)
                continue;
            throw new InvalidOperationException(ErrorMessage(created));
        }

        throw new InvalidOperationException("A submission branch for that mod is already open.");
    }

    private async Task<PullRequestLink> OpenPullRequestAsync(string token, string head, string title, string body, CancellationToken cancellationToken)
    {
        var json = "{\"title\":" + Quote(title) + ",\"head\":" + Quote(head) + ",\"base\":\"main\",\"body\":" + Quote(body) + "}";
        var url = RepoUrl(ModCatalog.Owner, ModCatalog.Repository) + "/pulls";
        using var doc = RequireOk(await SendAsync(Api(HttpMethod.Post, url, token, json), cancellationToken).ConfigureAwait(false));
        var number = doc.RootElement.TryGetProperty("number", out var numberValue) && numberValue.TryGetInt32(out var parsed) ? parsed : 0;
        var html = Text(doc.RootElement, "html_url");
        if (number <= 0)
            throw new InvalidOperationException("GitHub did not open a pull request.");
        return new PullRequestLink(number, html);
    }

    private async Task<ApiResult> PostFormAsync(string url, Dictionary<string, string> fields, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Accept.ParseAdd("application/json");
        request.Content = new FormUrlEncodedContent(fields);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        return new ApiResult((int)response.StatusCode, body);
    }

    private async Task<ApiResult> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        using (var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false))
        {
            var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new GitHubAuthException("GitHub sign-in expired. Sign in again.");
            return new ApiResult((int)response.StatusCode, body);
        }
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content == null)
            return "";
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static HttpRequestMessage Api(HttpMethod method, string url, string token, string? json = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        if (json != null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static JsonDocument RequireOk(ApiResult result)
    {
        if (result.Status is < 200 or >= 300)
            throw new InvalidOperationException(ErrorMessage(result));
        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(result.Body) ? "{}" : result.Body);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("GitHub sent an unexpected response.");
        }
    }

    private static string ErrorMessage(ApiResult result)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(result.Body) ? "{}" : result.Body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in new[] { "message", "error_description" })
                {
                    if (!doc.RootElement.TryGetProperty(name, out var message) || message.ValueKind != JsonValueKind.String)
                        continue;
                    var text = message.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                        return text!;
                }
            }
        }
        catch (JsonException)
        {
        }

        return "GitHub returned " + result.Status + ".";
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value);

    private static string Text(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return "";
        return value.GetString()?.Trim() ?? "";
    }

    private static int Number(JsonElement element, string name, int fallback)
    {
        if (element.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) && parsed > 0)
            return parsed;
        return fallback;
    }

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool IsGitHubHttps(string value, out Uri uri)
    {
        var ok = Uri.TryCreate(value, UriKind.Absolute, out uri!)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && uri.UserInfo.Length == 0;
        if (!ok)
            uri = null!;
        return ok;
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Redirect
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static string RepoUrl(string owner, string repo) =>
        "https://api.github.com/repos/" + owner + "/" + repo;

    private readonly record struct ApiResult(int Status, string Body);

    private readonly record struct RepoAccess(bool Push, bool Admin);

    private readonly record struct CommitHead(string CommitSha, string TreeSha);
}
