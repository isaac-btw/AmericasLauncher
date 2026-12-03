// SPDX-License-Identifier: GPL-2.0-only
using System.Net.Http;
using System.IO;
using System.Text.Json;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

public sealed record RunnerDistribution(string Id, string Name, string ApiUrl, string ReleasesUrl,
    string[] AssetNames, string[] ManagedFiles, string[] RequiredFiles, bool Zip)
{
    public static readonly RunnerDistribution Foxhound = new("foxhound", "Foxhound",
        "https://api.github.com/repos/readmet3xt-lab/foxhound/releases", "https://github.com/readmet3xt-lab/foxhound/releases",
        ["foxhound-windows-x64.zip"], ["Foxhound.exe", "victory.exe", "LICENSE", "README.txt", "THIRD_PARTY_NOTICES.md"],
        ["Foxhound.exe", "victory.exe"], true);
    public static readonly RunnerDistribution Leila = new("leila", "Leila",
        "https://api.github.com/repos/tshadofr/Leila/releases", "https://github.com/tshadofr/Leila/releases",
        ["leila.exe"], ["leila.exe"], ["leila.exe"], false);
    // Keep the existing nvidia identity: this is a distribution rename, not a user-data migration.
    public static readonly RunnerDistribution Darner = new("nvidia", "Darner",
        "https://api.github.com/repos/isaac-btw/americaslauncher/contents/link-for-darner/link.txt?ref=main", "https://codefloe.com/TrustNo1/Darner/releases",
        ["darner.exe", "victory.exe"], ["darner.exe", "victory.exe"], [], false);

    public static RunnerDistribution? ForId(string id) => id switch
    { "foxhound" => Foxhound, "leila" => Leila, "nvidia" => Darner, _ => null };
}

/// <summary>Discovery only. Missing classification is never interpreted as stable.</summary>
public sealed class RunnerReleaseCatalog(HttpClient http)
{
    public async Task<List<ReleaseArtifact>> GetAsync(RunnerDistribution distribution, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        ct = timeout.Token;
        var result = new List<ReleaseArtifact>();
        if (distribution == RunnerDistribution.Darner)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, distribution.ApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github.raw");
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var manifest = await response.Content.ReadAsStringAsync(ct);
            foreach (var line in manifest.Split('\n'))
            {
                var match = System.Text.RegularExpressions.Regex.Match(line.Trim(), @"^Darner\s+(\S+)\s*=\s*(https://\S+)$");
                if (!match.Success || !Uri.TryCreate(match.Groups[2].Value, UriKind.Absolute, out var url)) continue;
                result.Add(new ReleaseArtifact(null, match.Groups[1].Value, false, default, distribution.ReleasesUrl,
                    null, "darner.exe", url.AbsoluteUri, null, null, null) { Classified = false });
            }
            if (result.Count == 0) throw new InvalidDataException("link.txt has no Darner download link.");
            return result.OrderByDescending(r => r.Tag, Comparer<string>.Create(CompareTags)).ToList();
        }
        for (var page = 1; page <= 100; page++)
        {
            using var response = await http.GetAsync($"{distribution.ApiUrl}?per_page=100&limit=100&page={page}", ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid release response.");
            result.AddRange(Parse(doc.RootElement, distribution));
            if (doc.RootElement.GetArrayLength() < 100)
                return result.DistinctBy(r => (r.ReleaseId, r.Tag)).OrderByDescending(r => r.PublishedAt).ToList();
        }
        throw new InvalidDataException("Release listing exceeded 100 pages; no partial update decision was made.");
    }

    /// <summary>Compares two tags by the numbers they contain (v2026.12.02.10 &gt; v2026.12.02.9).</summary>
    private static int CompareTags(string a, string b)
    {
        static long[] Numbers(string t) =>
            System.Text.RegularExpressions.Regex.Matches(t, @"\d+").Select(m => long.Parse(m.Value)).ToArray();
        var x = Numbers(a);
        var y = Numbers(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var xi = i < x.Length ? x[i] : 0;
            var yi = i < y.Length ? y[i] : 0;
            if (xi != yi) return xi.CompareTo(yi);
        }
        return 0;
    }

    public static List<ReleaseArtifact> Parse(JsonElement root, RunnerDistribution distribution)
    {
        var result = new List<ReleaseArtifact>();
        foreach (var release in root.EnumerateArray())
        {
            if (!release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("prerelease", out var pre) || pre.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !DateTimeOffset.TryParse(Text(release, "published_at"), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var published)) continue;
            var tag = Text(release, "tag_name");
            if (string.IsNullOrWhiteSpace(tag) || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            foreach (var name in distribution.AssetNames)
            {
                var matching = assets.EnumerateArray().Where(a => string.Equals(Text(a, "name"), name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matching.Count != 1) continue;
                var asset = matching[0];
                var url = Text(asset, "browser_download_url");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") continue;
                var state = Text(asset, "state");
                if (state.Length > 0 && state != "uploaded") continue;
                var digest = Text(asset, "digest");
                // Preserve the authoritative checksum already shipped by the launcher for this Leila release.
                if (digest.Length == 0 && distribution.Id == "leila" && tag == "v1.0.0")
                    digest = "sha256:c79e0264a17807e407ba15d8a8f05d6329b3418352e32e7afc8fcea902190b08";
                result.Add(new(Number(release, "id"), tag, pre.GetBoolean(), published,
                    Text(release, "html_url"), Number(asset, "id"), name, url, Number(asset, "size"),
                    NullText(asset, "updated_at"), digest.Length == 0 ? null : digest));
                break;
            }
        }
        return result.OrderByDescending(r => r.PublishedAt).ToList();
    }

    private static string Text(JsonElement el, string key) => el.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
    private static string? NullText(JsonElement el, string key) => Text(el, key) is { Length: > 0 } s ? s : null;
    private static long? Number(JsonElement el, string key) => el.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) ? n : null;
}
