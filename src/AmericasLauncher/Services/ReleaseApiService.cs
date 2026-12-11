// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

public enum ReleaseProvider
{
    GitHub,
    Gitea
}

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size, string? Sha256);

public sealed record ReleaseInfo(
    string TagName,
    string Name,
    string HtmlUrl,
    string Body,
    bool IsPrerelease,
    bool IsDraft,
    IReadOnlyList<ReleaseAsset> Assets);

public sealed class ReleaseApiRateLimitException : HttpRequestException
{
    public DateTimeOffset? ResetAt { get; }

    public ReleaseApiRateLimitException(string message, HttpStatusCode statusCode, DateTimeOffset? resetAt, Exception? inner = null)
        : base(message, inner, statusCode)
    {
        ResetAt = resetAt;
    }
}

/// <summary>
/// Unified GitHub &amp; Gitea release API client with in-memory/disk ETag caching,
/// rate-limit handling (X-RateLimit-Reset + GitHub web redirect fallback), optional token auth,
/// glob asset matching, and SHA-256 verified downloads.
/// </summary>
public sealed class ReleaseApiService
{
    private static Func<string?>? _sharedTokenProvider;

    public static ReleaseApiService Shared { get; } = new(tokenProvider: () => _sharedTokenProvider?.Invoke());

    public static void ConfigureToken(Func<string?> tokenProvider) => _sharedTokenProvider = tokenProvider;

    private sealed record CacheEntry(string? ETag, string Json);

    private readonly HttpClient _http;
    private readonly TimeSpan _apiTimeout;
    private readonly string _cacheDir;
    private readonly Func<string?>? _tokenProvider;
    private readonly ConcurrentDictionary<string, CacheEntry> _memCache = new(StringComparer.OrdinalIgnoreCase);

    public ReleaseApiService(
        HttpMessageHandler? handler = null,
        string? cacheDir = null,
        Func<string?>? tokenProvider = null,
        TimeSpan? apiTimeout = null)
    {
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromMinutes(10) }
            : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"AmericasLauncher/{LauncherUpdateService.CurrentVersionString}");
        _cacheDir = string.IsNullOrWhiteSpace(cacheDir)
            ? Path.Combine(Paths.Root, "http-cache")
            : cacheDir;
        _tokenProvider = tokenProvider;
        // A release check is a small JSON answer; only downloads get _http's long timeout.
        _apiTimeout = apiTimeout ?? TimeSpan.FromSeconds(20);
    }

    public static string BuildApiUrl(ReleaseProvider provider, string siteBaseUrl, string ownerRepo, string endpoint)
    {
        var baseUrl = siteBaseUrl.TrimEnd('/');
        var rel = endpoint.TrimStart('/');
        return provider == ReleaseProvider.Gitea
            ? $"{baseUrl}/api/v1/repos/{ownerRepo}/{rel}"
            : $"{baseUrl}/repos/{ownerRepo}/{rel}";
    }

    public static string DefaultApiSite(ReleaseProvider provider) =>
        provider == ReleaseProvider.Gitea ? "https://git.gtahub.st" : "https://api.github.com";

    public async Task<ReleaseInfo?> GetLatestReleaseAsync(
        ReleaseProvider provider,
        string siteBaseUrl,
        string ownerRepo,
        CancellationToken ct = default)
    {
        var apiSite = string.IsNullOrWhiteSpace(siteBaseUrl) ? DefaultApiSite(provider) : siteBaseUrl;
        var url = BuildApiUrl(provider, apiSite, ownerRepo, "releases/latest");
        try
        {
            using var doc = await FetchJsonDocumentAsync(url, provider, ct);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? ParseRelease(doc.RootElement) : null;
        }
        catch (ReleaseApiRateLimitException) when (provider == ReleaseProvider.GitHub)
        {
            var fallback = await TryGitHubWebLatestFallbackAsync(ownerRepo, ct);
            if (fallback != null) return fallback;
            throw;
        }
    }

    public async Task<List<ReleaseInfo>> GetReleasesAsync(
        ReleaseProvider provider,
        string siteBaseUrl,
        string ownerRepo,
        int limit = 30,
        CancellationToken ct = default)
    {
        var apiSite = string.IsNullOrWhiteSpace(siteBaseUrl) ? DefaultApiSite(provider) : siteBaseUrl;
        var endpoint = provider == ReleaseProvider.Gitea
            ? $"releases?limit={limit}"
            : $"releases?per_page={limit}";
        var url = BuildApiUrl(provider, apiSite, ownerRepo, endpoint);
        using var doc = await FetchJsonDocumentAsync(url, provider, ct);
        var list = new List<ReleaseInfo>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            list.Add(ParseRelease(el));
        }
        return list;
    }

    public async Task<JsonElement> GetJsonAsync(string url, ReleaseProvider provider = ReleaseProvider.GitHub, CancellationToken ct = default)
    {
        using var doc = await FetchJsonDocumentAsync(url, provider, ct);
        return doc.RootElement.Clone();
    }

    public async Task DownloadFileAsync(
        string url,
        string destinationPath,
        string? expectedSha256 = null,
        Action<long, long>? onProgress = null,
        CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var part = $"{destinationPath}.{Guid.NewGuid():N}.part";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("*/*");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? 0;
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    onProgress?.Invoke(done, total);
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                await using var check = File.OpenRead(part);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(check, ct)).ToLowerInvariant();
                if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Downloaded file SHA-256 mismatch (expected {expectedSha256}, got {actual}).");
            }

            File.Move(part, destinationPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { /* best effort */ }
        }
    }

    public static ReleaseAsset? MatchAsset(
        ReleaseInfo release,
        IEnumerable<string> includeGlobs,
        IEnumerable<string>? excludeGlobs = null)
    {
        var excludes = (excludeGlobs ?? Array.Empty<string>())
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Select(GlobToRegex)
            .ToArray();

        foreach (var pattern in includeGlobs)
        {
            if (string.IsNullOrWhiteSpace(pattern)) continue;
            var re = GlobToRegex(pattern);
            foreach (var asset in release.Assets)
            {
                if (string.IsNullOrWhiteSpace(asset.DownloadUrl)) continue;
                if (!re.IsMatch(asset.Name)) continue;
                if (excludes.Any(ex => ex.IsMatch(asset.Name))) continue;
                return asset;
            }
        }

        return null;
    }

    private async Task<JsonDocument> FetchJsonDocumentAsync(string url, ReleaseProvider provider, CancellationToken ct)
    {
        var cached = TryGetCached(url);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (provider == ReleaseProvider.GitHub)
        {
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            // The token is the user's GitHub credential: no other host may see it.
            var token = req.RequestUri is { Scheme: "https", Host: "api.github.com" } ? ResolveToken() : null;
            if (!string.IsNullOrWhiteSpace(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else
        {
            req.Headers.Accept.ParseAdd("application/json");
        }

        if (!string.IsNullOrWhiteSpace(cached?.ETag) && EntityTagHeaderValue.TryParse(cached.ETag, out var etag))
            req.Headers.IfNoneMatch.Add(etag);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_apiTimeout);
        using var resp = await _http.SendAsync(req, timeout.Token);

        if (resp.StatusCode == HttpStatusCode.NotModified && cached != null)
            return JsonDocument.Parse(cached.Json);

        if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            var resetAt = TryGetRateLimitReset(resp);
            if (cached != null)
                return JsonDocument.Parse(cached.Json);

            var resetNote = resetAt is { } dt
                ? $" (resets at {dt.ToLocalTime():HH:mm})"
                : string.Empty;
            throw new ReleaseApiRateLimitException(
                $"API rate limit reached{(int)resp.StatusCode switch { 429 => " (429)", _ => " (403)" }}{resetNote}.",
                resp.StatusCode,
                resetAt);
        }

        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct);
        var respEtag = resp.Headers.ETag?.ToString();
        StoreCached(url, respEtag, json);
        return JsonDocument.Parse(json);
    }

    private async Task<ReleaseInfo?> TryGitHubWebLatestFallbackAsync(string ownerRepo, CancellationToken ct)
    {
        try
        {
            var webUrl = $"https://github.com/{ownerRepo}/releases/latest";
            using var req = new HttpRequestMessage(HttpMethod.Head, webUrl);
            req.Headers.Accept.ParseAdd("text/html");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();

            var finalUri = resp.RequestMessage?.RequestUri ?? resp.Headers.Location;
            if (finalUri == null) return null;

            const string marker = "/releases/tag/";
            var path = finalUri.AbsolutePath;
            var at = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;

            var tag = Uri.UnescapeDataString(path[(at + marker.Length)..].Trim('/'));
            if (string.IsNullOrWhiteSpace(tag)) return null;

            return new ReleaseInfo(
                TagName: tag,
                Name: tag,
                HtmlUrl: finalUri.ToString(),
                Body: string.Empty,
                IsPrerelease: false,
                IsDraft: false,
                Assets: Array.Empty<ReleaseAsset>());
        }
        catch
        {
            return null;
        }
    }

    private string? ResolveToken()
    {
        var configured = _tokenProvider?.Invoke();
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        var env = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
    }

    private static DateTimeOffset? TryGetRateLimitReset(HttpResponseMessage resp)
    {
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), out var unix))
        {
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        }
        return null;
    }

    private CacheEntry? TryGetCached(string url)
    {
        if (_memCache.TryGetValue(url, out var mem)) return mem;
        try
        {
            var key = CacheKey(url);
            var jsonPath = Path.Combine(_cacheDir, key + ".json");
            if (!File.Exists(jsonPath)) return null;
            var etagPath = Path.Combine(_cacheDir, key + ".etag");
            var etag = File.Exists(etagPath) ? File.ReadAllText(etagPath).Trim() : null;
            var entry = new CacheEntry(etag, File.ReadAllText(jsonPath));
            _memCache[url] = entry;
            return entry;
        }
        catch
        {
            return null;
        }
    }

    private void StoreCached(string url, string? etag, string json)
    {
        var entry = new CacheEntry(etag, json);
        _memCache[url] = entry;
        try
        {
            Directory.CreateDirectory(_cacheDir);
            var key = CacheKey(url);
            File.WriteAllText(Path.Combine(_cacheDir, key + ".json"), json, new UTF8Encoding(false));
            if (!string.IsNullOrWhiteSpace(etag))
                File.WriteAllText(Path.Combine(_cacheDir, key + ".etag"), etag, new UTF8Encoding(false));
        }
        catch
        {
            // Disk cache is best-effort.
        }
    }

    private static string CacheKey(string url) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();

    private static ReleaseInfo ParseRelease(JsonElement el)
    {
        var tag = Str(el, "tag_name");
        var name = Str(el, "name");
        var htmlUrl = Str(el, "html_url");
        var body = Str(el, "body");
        var pre = el.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
        var draft = el.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True;

        var assets = new List<ReleaseAsset>();
        if (el.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object) continue;
                var aName = Str(a, "name");
                var aUrl = Str(a, "browser_download_url");
                var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                var digest = Str(a, "digest");
                string? sha256 = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    ? digest[7..].ToLowerInvariant()
                    : null;
                assets.Add(new ReleaseAsset(aName, aUrl, size, sha256));
            }
        }

        return new ReleaseInfo(tag, name.Length > 0 ? name : tag, htmlUrl, body, pre, draft, assets);
    }

    private static string Str(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static Regex GlobToRegex(string glob)
    {
        var escaped = Regex.Escape(glob.Trim()).Replace(@"\*", ".*").Replace(@"\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
