// SPDX-License-Identifier: GPL-2.0-only
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Xml;

namespace AmericasLauncher.Services;

/// <summary>The GitHub API refused a request because the request limit of this network is used up.</summary>
public sealed class GitHubRateLimitException(string message) : HttpRequestException(message);

/// <summary>
/// Handles a rate-limit answer of api.github.com. Without a token GitHub allows 60 API requests an hour per IP
/// address, and answers 403 or 429 after that. A request for a repository's releases is then answered from
/// github.com's own release pages (<see cref="GitHubReleasePages"/>), which that limit does not cover. Anything else,
/// or pages that cannot be read, becomes a <see cref="GitHubRateLimitException"/> that says so and when the limit
/// resets; passed on as it is, the answer reads like a broken link or a network fault.
/// </summary>
public sealed class GitHubRateLimitHandler : DelegatingHandler
{
    // Some callers need metadata that the release pages cannot supply.
    internal static readonly HttpRequestOptionsKey<bool> RequireApi = new("AmericasLauncher.RequireGitHubApi");
    private const string GtahubPrimary = "git.gtahub.st";
    private const string GtahubMirror = "git.gtahub.pk";
    private static volatile bool _preferGtahubMirror;

    public GitHubRateLimitHandler() : base(new HttpClientHandler
    {
        SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
    }) { }

    /// <summary>For a client that needs its own connection settings (no redirects, no cookies).</summary>
    public GitHubRateLimitHandler(HttpMessageHandler inner) : base(inner) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var originalUri = request.RequestUri;
        if (originalUri != null && IsGtahubHost(originalUri.Host) && (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head))
        {
            var firstHost = _preferGtahubMirror ? GtahubMirror : originalUri.Host;
            var fallbackHost = string.Equals(firstHost, GtahubPrimary, StringComparison.OrdinalIgnoreCase) ? GtahubMirror : GtahubPrimary;

            request.RequestUri = WithHost(originalUri, firstHost);
            try
            {
                return await base.SendAsync(request, ct);
            }
            catch (HttpRequestException)
            {
                try
                {
                    using var retry = CloneGetLikeRequest(request, WithHost(originalUri, fallbackHost));
                    var mirrorResp = await base.SendAsync(retry, ct);
                    _preferGtahubMirror = string.Equals(fallbackHost, GtahubMirror, StringComparison.OrdinalIgnoreCase);
                    return mirrorResp;
                }
                catch (HttpRequestException mirrorEx)
                {
                    throw WrapGtahubNetworkError(mirrorEx);
                }
            }
        }

        var resp = await base.SendAsync(request, ct);
        if (!IsRateLimited(request, resp)) return resp;
        var message = $"GitHub's request limit for this network was reached{ResetNote(resp)}. Please try again later.";
        resp.Dispose();
        if (request.Options.TryGetValue(RequireApi, out bool required) && required)
            throw new GitHubRateLimitException(message);
        if (request.Method == HttpMethod.Get && GitHubReleasePages.ParseApiRequest(request.RequestUri) is { } api)
        {
            try
            {
                var (json, noRelease) = await GitHubReleasePages.ApiAnswerAsync(base.SendAsync, api, ct);
                if (noRelease) return Answer(request, HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
                if (json != null) return Answer(request, HttpStatusCode.OK, json);
            }
            catch (Exception ex) when (ex is HttpRequestException or XmlException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The pages did not help either: the limit and its reset time is what the user needs to read.
            }
        }
        throw new GitHubRateLimitException(message);
    }

    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status, string json) =>
        new(status) { RequestMessage = request, Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>429, or 403 with no requests left or a Retry-After. Any other 403 (a private repository) is passed on.</summary>
    private static bool IsRateLimited(HttpRequestMessage request, HttpResponseMessage resp)
    {
        if (!string.Equals(request.RequestUri?.Host, "api.github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (resp.StatusCode == HttpStatusCode.TooManyRequests) return true;
        if (resp.StatusCode != HttpStatusCode.Forbidden) return false;
        return resp.Headers.RetryAfter != null
            || (resp.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.FirstOrDefault() == "0");
    }

    /// <summary>" (resets at 14:05)" from the X-RateLimit-Reset header (Unix seconds), or "" when it is missing.</summary>
    private static string ResetNote(HttpResponseMessage resp)
    {
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), out var unix))
            return $" (resets at {DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime():HH:mm})";
        return "";
    }

    private static HttpRequestException WrapGtahubNetworkError(HttpRequestException ex)
    {
        var inner = ex.InnerException?.Message;
        var isSslOrBlock = ex.InnerException is AuthenticationException
            || ex.Message.Contains("SSL connection", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("actively refused", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("connection reset", StringComparison.OrdinalIgnoreCase)
            || (inner != null && (inner.Contains("reset", StringComparison.OrdinalIgnoreCase)
                || inner.Contains("closed", StringComparison.OrdinalIgnoreCase)
                || inner.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                || inner.Contains("TLS", StringComparison.OrdinalIgnoreCase)
                || inner.Contains("refused", StringComparison.OrdinalIgnoreCase)));

        if (!isSslOrBlock) return ex;

        var details = string.IsNullOrWhiteSpace(inner) ? "" : $"\nDetails: {inner}";
        var message =
            $"{ex.Message}{details}\n\n" +
            "Your ISP or network may be blocking or intercepting gtahub.st / gtahub.pk.\n\n" +
            "How to fix:\n" +
            "1. Use a VPN (most reliable fix).\n" +
            "2. Change DNS to 1.1.1.1 (Cloudflare) or 8.8.8.8 (Google) and enable DNS over HTTPS (DoH) in Windows settings.\n" +
            "3. Disable HTTPS/SSL scanning for AmericasLauncher.exe in your antivirus, or add an exception.\n" +
            "4. Run Windows Update to keep root certificates up to date.";
        return new HttpRequestException(message, ex, ex.StatusCode);
    }

    private static bool IsGtahubHost(string host) =>
        string.Equals(host, GtahubPrimary, StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, GtahubMirror, StringComparison.OrdinalIgnoreCase);

    private static Uri WithHost(Uri uri, string host) => new UriBuilder(uri) { Host = host }.Uri;

    private static HttpRequestMessage CloneGetLikeRequest(HttpRequestMessage source, Uri newUri)
    {
        var clone = new HttpRequestMessage(source.Method, newUri) { Version = source.Version };
        foreach (var header in source.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }
}
