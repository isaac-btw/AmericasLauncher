// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using AmericasLauncher.Services;
using Xunit;

namespace AmericasLauncher.Tests;

public sealed class ReleaseApiServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "al-relapi-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<HttpRequestMessage> Requests { get; } = new();

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_responder(request));
        }
    }

    [Fact]
    public async Task ETag_Cache_Sends_IfNoneMatch_And_Reuses_Cached_Body_On_304()
    {
        var call = 0;
        var handler = new StubHandler(req =>
        {
            call++;
            if (call == 1)
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"tag_name":"v1.2.3","assets":[{"name":"app.zip","browser_download_url":"https://example.test/app.zip","size":12,"digest":"sha256:ABCDEF"}]}""", Encoding.UTF8, "application/json")
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"abc123\"");
                return resp;
            }

            Assert.Contains(req.Headers.IfNoneMatch, e => e.Tag == "\"abc123\"");
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        var svc = new ReleaseApiService(handler, _tempDir);
        var first = await svc.GetLatestReleaseAsync(ReleaseProvider.GitHub, "https://api.github.com", "owner/repo");
        var second = await svc.GetLatestReleaseAsync(ReleaseProvider.GitHub, "https://api.github.com", "owner/repo");

        Assert.NotNull(first);
        Assert.Equal("v1.2.3", first!.TagName);
        Assert.Equal("abcdef", first.Assets[0].Sha256);
        Assert.NotNull(second);
        Assert.Equal("v1.2.3", second!.TagName);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RateLimit_Falls_Back_To_GitHub_Web_Redirect_When_Uncached()
    {
        var handler = new StubHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.Host == "api.github.com")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Forbidden);
                resp.Headers.Add("X-RateLimit-Reset", "1893456000");
                return resp;
            }

            if (req.Method == HttpMethod.Head && req.RequestUri!.Host == "github.com")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = new HttpRequestMessage(HttpMethod.Head, "https://github.com/owner/repo/releases/tag/v2.0.1")
                };
                return redirect;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var svc = new ReleaseApiService(handler, _tempDir);
        var release = await svc.GetLatestReleaseAsync(ReleaseProvider.GitHub, "https://api.github.com", "owner/repo");

        Assert.NotNull(release);
        Assert.Equal("v2.0.1", release!.TagName);
    }

    [Fact]
    public async Task RateLimit_Throws_ReleaseApiRateLimitException_When_No_Fallback_Succeeds()
    {
        var handler = new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            resp.Headers.Add("X-RateLimit-Reset", "1893456000");
            return resp;
        });

        var svc = new ReleaseApiService(handler, _tempDir);
        var ex = await Assert.ThrowsAsync<ReleaseApiRateLimitException>(
            () => svc.GetReleasesAsync(ReleaseProvider.GitHub, "https://api.github.com", "owner/repo"));

        Assert.NotNull(ex.ResetAt);
        Assert.Contains("429", ex.Message);
    }

    [Fact]
    public async Task DownloadFileAsync_Verifies_Sha256_And_Cleans_Part_On_Mismatch()
    {
        var payload = Encoding.UTF8.GetBytes("hello-runner-binary");
        var goodSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        var svc = new ReleaseApiService(handler, _tempDir);
        var okPath = Path.Combine(_tempDir, "ok.exe");
        await svc.DownloadFileAsync("https://example.test/ok.exe", okPath, goodSha);
        Assert.True(File.Exists(okPath));

        var badPath = Path.Combine(_tempDir, "bad.exe");
        await Assert.ThrowsAsync<InvalidDataException>(
            () => svc.DownloadFileAsync("https://example.test/bad.exe", badPath, new string('0', 64)));
        Assert.False(File.Exists(badPath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.part"));
    }

    [Theory]
    [InlineData("https://api.github.com/repos/owner/repo/releases", "Bearer secret")]
    [InlineData("https://git.larpcity.xyz/api/v1/repos/larpcity/larp/releases", null)]
    [InlineData("http://api.github.com/repos/owner/repo/releases", null)]
    public async Task GitHub_Token_Is_Only_Sent_To_GitHub_Over_Https(string url, string? expected)
    {
        string? sent = null;
        var handler = new StubHandler(req =>
        {
            sent = req.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        });
        var svc = new ReleaseApiService(handler, _tempDir, () => "secret");

        await svc.GetJsonAsync(url);

        Assert.Equal(expected, sent);
    }

    private sealed class SilentServer : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        }
    }

    [Fact]
    public async Task A_Release_Check_Gives_Up_On_A_Server_That_Does_Not_Answer()
    {
        var svc = new ReleaseApiService(new SilentServer(), _tempDir, apiTimeout: TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.GetJsonAsync("https://api.github.com/repos/owner/repo/releases"));
    }

    [Fact]
    public void MatchAsset_Respects_Include_And_Exclude_Globs()
    {
        var rel = new ReleaseInfo(
            "v1.0", "v1.0", "", "", false, false,
            new[]
            {
                new ReleaseAsset("larp-windows-UPDATE.zip", "https://example.test/upd.zip", 10, null),
                new ReleaseAsset("larp-windows-FULL.zip", "https://example.test/full.zip", 100, null),
            });

        var matched = ReleaseApiService.MatchAsset(rel, ["*.zip"], ["*update*"]);
        Assert.NotNull(matched);
        Assert.Equal("larp-windows-FULL.zip", matched!.Name);
    }
}
