// SPDX-License-Identifier: GPL-2.0-only
using System.Net;
using AmericasLauncher.Services;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("Passed " + description);
}

// git.vodka.build (Gitea, earlier git.gtahub.st): the host is matched exactly, and the old GitHub address of Vodka is the same runner.
Check(VodkaSource.IsGitea("https://git.vodka.build/skuza/vodka"), "the Gitea host is recognised");
Check(!VodkaSource.IsGitea("https://github.com/skuza-oss/vodka"), "GitHub is not Gitea");
Check(VodkaSource.IsGitea("https://git.gtahub.st/skuza/vodka"), "the earlier Gitea host is still recognised");
Check(VodkaSource.ReleasesApi("https://git.gtahub.st/skuza/vodka", "skuza/vodka") == "https://git.gtahub.st/api/v1/repos/skuza/vodka/releases?limit=50", "the earlier host asks its own API");
Check(!VodkaSource.IsGitea("https://mirror.example/git.vodka.build/owner/repo"), "a mirror with the name in its path is not Gitea");
Check(!VodkaSource.IsGitea("https://git.vodka.build.evil.example/owner/repo"), "a host that only starts with the name is not Gitea");
Check(VodkaSource.RepoPath("https://mirror.example/git.vodka.build/owner/repo") == null, "a mirror gives no repository path");
Check(VodkaSource.RepoPath("https://git.vodka.build/skuza/vodka.git") == "skuza/vodka", "repository path without .git");
Check(VodkaSource.RepoPath("git@github.com:owner/repo.git") == "owner/repo", "ssh GitHub address");
Check(VodkaSource.Identity("https://github.com/skuza-oss/vodka") == VodkaSource.Identity("https://git.vodka.build/skuza/vodka"), "Vodka's GitHub release state still belongs to Vodka");
Check(VodkaSource.Identity("https://github.com/other/vodka") != VodkaSource.Identity("https://git.vodka.build/skuza/vodka"), "another repository is not Vodka");
Check(VodkaSource.ReleasesApi("https://git.vodka.build/skuza/vodka", "skuza/vodka") == "https://git.vodka.build/api/v1/repos/skuza/vodka/releases?limit=50", "Gitea release list address");
Check(VodkaSource.ReleasesApi("https://github.com/o/r", "o/r") == "https://api.github.com/repos/o/r/releases?per_page=50", "GitHub release list address");

// The requests go to Gitea's addresses, and Gitea's answer (same shape as GitHub's) is read.
var requested = new List<string>();
VodkaSource.Http = new HttpClient(new Fake(requested));
var gitea = "https://git.vodka.build/skuza/vodka";
var releases = await GitHubReleases.ListAsync(gitea);
Check(releases.Count == 2 && releases[0].Tag == "v0.9.0" && !releases[0].Prerelease && releases[1].Prerelease, "Gitea release list is read, drafts left out");
Check(releases[0].Usable?.Url == "https://git.vodka.build/skuza/vodka/releases/download/v0.9.0/vodka-win-x64.zip", "Gitea release file");
Check(await VodkaSource.LatestReleaseTagAsync(gitea) == "v0.9.0", "Gitea latest release");
var tags = await VodkaSource.ReleaseTagsAsync(gitea);
Check(tags.Count == 2 && tags[1].PreRelease, "Gitea version list");
var folder = Directory.CreateTempSubdirectory("gitea-script-").FullName;
try
{
    var script = await VodkaSource.DownloadRuntimeScriptAsync(gitea, folder);
    Check(File.ReadAllText(script) == "# script", "runtime script is saved");
}
finally { Directory.Delete(folder, true); }
Check(requested.All(u => u.StartsWith("https://git.vodka.build/")), "no request went to GitHub");
Check(requested.Contains("https://git.vodka.build/skuza/vodka/raw/tag/v0.9.0/scripts/get-runtimes.ps1"), "runtime script comes from the raw tag address");

sealed class Fake(List<string> log) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.ToString();
        log.Add(url);
        const string one = """{"tag_name":"v0.9.0","draft":false,"prerelease":false,"assets":[{"name":"vodka-win-x64.zip","size":10,"browser_download_url":"https://git.vodka.build/skuza/vodka/releases/download/v0.9.0/vodka-win-x64.zip"}]}""";
        var body = url switch
        {
            "https://git.vodka.build/api/v1/repos/skuza/vodka/releases?limit=50" =>
                "[" + one + ",{\"tag_name\":\"v0.9.0-rc1\",\"draft\":false,\"prerelease\":true,\"assets\":[]},{\"tag_name\":\"v0.8\",\"draft\":true,\"prerelease\":false,\"assets\":[]}]",
            "https://git.vodka.build/api/v1/repos/skuza/vodka/releases/latest" => one,
            "https://git.vodka.build/skuza/vodka/raw/tag/v0.9.0/scripts/get-runtimes.ps1" => "# script",
            _ => null,
        };
        return Task.FromResult(body == null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
