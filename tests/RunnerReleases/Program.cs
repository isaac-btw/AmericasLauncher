// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

if (args is ["interrupt", var root])
{
    var crash = new RunnerInstallation(RunnerDistribution.Foxhound, Path.Combine(root, "active"), Path.Combine(root, "store"),
        point => { if (point == "after:Foxhound.exe") Environment.Exit(91); });
    crash.Activate(Path.Combine(root, "new"), Fixtures.Artifact("v0.8.3"), "", "v0.8.2");
    return 99;
}

var tests = new List<(string, Func<Task>)>();
void Test(string name, Action test) => tests.Add((name, () => { test(); return Task.CompletedTask; }));
void AsyncTest(string name, Func<Task> test) => tests.Add((name, test));
void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}"); }
void True(bool value) { if (!value) throw new Exception("Assertion failed"); }
void Throws(Action action) { try { action(); } catch { return; } throw new Exception("Expected failure"); }
async Task ThrowsAsync(Func<Task> action) { try { await action(); } catch { return; } throw new Exception("Expected failure"); }
List<ReleaseArtifact> Parse(params object[] entries)
{
    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(entries));
    return RunnerReleaseCatalog.Parse(doc.RootElement, RunnerDistribution.Foxhound);
}

Test("stable excludes prereleases and drafts regardless of tag", () =>
{
    var all = Parse(Fixtures.Release("v0.8.3", true), Fixtures.Release("v0.8.2", false), Fixtures.Release("v9", false, true));
    Equal(2, all.Count);
    Equal("v0.8.2", ReleaseSelection.Latest(all, new())!.Tag);
    Equal(2, ReleaseSelection.ForChannel(all, ReleaseChannel.Experimental).Count());
});
Test("metadata determines stability, never tag wording", () =>
{
    var all = Parse(Fixtures.Release("experimental-name", false));
    Equal("experimental-name", ReleaseSelection.Latest(all, new())!.Tag);
});
Test("non-semver publication ordering and native tie ordering", () =>
{
    var all = Parse(Fixtures.Release("z-old", false, date: "2026-01-01T00:00:00Z"),
        Fixtures.Release("2026.11.28.03", false), Fixtures.Release("a-tied", false));
    Equal("2026.11.28.03", all[0].Tag); Equal("a-tied", all[1].Tag); Equal("z-old", all[2].Tag);
});
Test("missing release classification and publication metadata fail closed", () =>
{
    Equal(0, Parse(new { tag_name = "x", assets = Array.Empty<object>() }).Count);
    var json = JsonSerializer.Serialize(Fixtures.Release("x", false)).Replace("\"prerelease\":false,", "");
    using var doc = JsonDocument.Parse("[" + json + "]");
    Equal(0, RunnerReleaseCatalog.Parse(doc.RootElement, RunnerDistribution.Foxhound).Count);
    Equal(0, Parse(Fixtures.Release("x", false, date: "")).Count);
});
Test("pin survives restart and policies remain independent", () =>
{
    using var temp = new Temporary();
    var store = new ConfigService(Path.Combine(temp.Path, "config.json"));
    var config = new AppConfig();
    config.RunnerReleases["foxhound"] = new() { Channel = ReleaseChannel.Experimental, PinnedTag = "v0.8.2" };
    config.RunnerReleases["leila"] = new(); store.Save(config);
    var restored = new ConfigService(Path.Combine(temp.Path, "config.json")).Load();
    Equal(ReleaseChannel.Experimental, restored.RunnerReleases["foxhound"].Channel);
    Equal(ReleaseChannel.Stable, restored.RunnerReleases["leila"].Channel);
    var all = Parse(Fixtures.Release("v0.8.3", true), Fixtures.Release("v0.8.2", false));
    Equal("v0.8.2", ReleaseSelection.Latest(all, restored.RunnerReleases["foxhound"])!.Tag);
    Equal(ArtifactStatus.Pinned, ReleaseSelection.Compare(Fixtures.Artifact("v0.8.2"), Fixtures.Artifact("v0.8.3"), restored.RunnerReleases["foxhound"]));
    restored.RunnerReleases["foxhound"].PinnedTag = null; store.Save(restored);
    Equal("v0.8.3", ReleaseSelection.Latest(all, store.Load().RunnerReleases["foxhound"])!.Tag);
});
Test("legacy settings migrate without changing user paths and source versions", () =>
{
    using var temp = new Temporary(); var file = Path.Combine(temp.Path, "config.json");
    File.WriteAllText(file, "{\"FoxHoundTag\":\"v0.8.2\",\"NvidiaFolder\":\"game\",\"InstalledVersions\":{\"xcl\":\"abc123\"},\"CustomCacheDir\":\"cache\"}");
    var store = new ConfigService(file); var config = store.Load(); store.Save(config); var result = store.Load();
    Equal("v0.8.2", result.FoxHoundTag); Equal("game", result.NvidiaFolder); Equal("cache", result.CustomCacheDir);
    Equal("abc123", result.InstalledVersions["xcl"]); Equal(0, result.RunnerReleases.Count);
    Equal(ReleaseChannel.Stable, new RunnerReleasePolicy().Channel);
});
Test("source runners have no binary release controls", () =>
{
    foreach (var id in new[] { "xcl", "mandy", "revictory", "custom", "custom2", "custom3" }) True(RunnerDistribution.ForId(id) == null);
});
Test("null and unrecognized new settings migrate to stable", () =>
{
    var config = JsonSerializer.Deserialize<AppConfig>("{\"RunnerReleases\":null}")!;
    Equal(ReleaseChannel.Stable, config.GetReleasePolicy("foxhound").Channel);
    config.RunnerReleases["foxhound"].Channel = (ReleaseChannel)99;
    config.RunnerReleases["foxhound"].PinnedTag = "  ";
    Equal(ReleaseChannel.Stable, config.GetReleasePolicy("foxhound").Channel);
    True(config.GetReleasePolicy("foxhound").PinnedTag == null);
    Equal(ReleaseChannel.Stable, config.GetReleasePolicy("leila").Channel);
});
Test("same tag asset identity distinguishes changed unchanged and unknown", () =>
{
    var original = Fixtures.Artifact("v0.8.3");
    Equal(ArtifactStatus.Unchanged, ReleaseSelection.Compare(original, original, new()));
    foreach (var updated in new[] { original with { AssetId = 999 }, original with { ReleaseId = 999 }, original with { Size = 999 },
        original with { UpdatedAt = "later" }, original with { Digest = "sha256:" + new string('b', 64) } })
        Equal(ArtifactStatus.ChangedArtifact, ReleaseSelection.Compare(original, updated, new()));
    Equal(ArtifactStatus.NewRelease, ReleaseSelection.Compare(original, original with { Tag = "new" }, new()));
    Equal(ArtifactStatus.Unknown, ReleaseSelection.Compare(null, original, new()));
    Equal(ArtifactStatus.Unknown, ReleaseSelection.Compare(original with { AssetId = null, UpdatedAt = null }, original, new()));
    Equal(ArtifactStatus.Unknown, ReleaseSelection.Compare(original, original with { Digest = null }, new()));
});
AsyncTest("GitHub API failure is not an empty or successful update", async () =>
{
    using var http = new HttpClient(new FakeHttp(_ => new(HttpStatusCode.Forbidden)));
    await ThrowsAsync(() => new RunnerReleaseCatalog(http).GetAsync(RunnerDistribution.Foxhound));
});
AsyncTest("malformed API response fails without partial results", async () =>
{
    using var http = new HttpClient(new FakeHttp(_ => new(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"error\"}") }));
    await ThrowsAsync(() => new RunnerReleaseCatalog(http).GetAsync(RunnerDistribution.Foxhound));
});
AsyncTest("release discovery paginates and orders by publication", async () =>
{
    var count = 0;
    using var http = new HttpClient(new FakeHttp(request =>
    {
        count++;
        var entries = count == 1 ? Enumerable.Range(1, 100).Select(i => Fixtures.Release("old-" + i, false, date: "2026-01-01T00:00:00Z")).ToArray()
            : new[] { Fixtures.Release("newest", false) };
        True(request.RequestUri!.Query.Contains("page=" + count));
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(entries)) };
    }));
    var all = await new RunnerReleaseCatalog(http).GetAsync(RunnerDistribution.Foxhound);
    Equal(2, count); Equal(101, all.Count); Equal("newest", all[0].Tag);
});
AsyncTest("Darner manifest sorts numeric tags, signed query and unclassified labels", async () =>
{
    using var http = new HttpClient(new FakeHttp(req => {
        True(req.RequestUri!.Host == "api.github.com" && req.Headers.Accept.Any(h => h.MediaType == "application/vnd.github.raw"));
        return new(HttpStatusCode.OK) { Content = new StringContent("Darner v2026.12.02.9 = https://example.test/one?x=a=b&y=c\nDarner v2026.12.02.10 = https://example.test/two") };
    }));
    var all = await new RunnerReleaseCatalog(http).GetAsync(RunnerDistribution.Darner);
    Equal("v2026.12.02.10", all[0].Label); Equal("v2026.12.02.9", all[1].Label); True(!all[0].Classified);
    Equal("?x=a=b&y=c", new Uri(all[1].DownloadUrl).Query);
});

foreach (var wrapped in new[] { false, true })
AsyncTest("verified complete ZIP " + (wrapped ? "with wrapper" : "flat"), async () =>
{
    using var temp = new Temporary(); var bytes = Fixtures.Zip(wrapped ? "folder/" : "");
    using var http = Fixtures.Download(bytes);
    var hash = await new RunnerArtifactValidator(http).PrepareAsync(RunnerDistribution.Foxhound, Fixtures.DownloadArtifact(bytes), temp.Path);
    Equal(Convert.ToHexString(SHA256.HashData(bytes)), hash);
    True(File.Exists(Path.Combine(temp.Path, "payload", "Foxhound.exe")));
    True(File.Exists(Path.Combine(temp.Path, "payload", "victory.exe")));
});
foreach (var failure in new[] { "empty", "size", "digest", "malformed-digest", "archive", "missing-exe", "invalid-pe", "path", "data", "duplicate", "cancel" })
AsyncTest("reject " + failure + " before activation", async () =>
{
    using var temp = new Temporary();
    var bytes = failure switch
    {
        "empty" => Array.Empty<byte>(), "archive" => Encoding.UTF8.GetBytes("not a zip"),
        "missing-exe" => Fixtures.Zip("", omitVictory: true), "invalid-pe" => Fixtures.Zip("", invalidExe: true),
        "path" => Fixtures.Zip("../"), "data" => Fixtures.Zip("", extra: "launcher.ini"),
        "duplicate" => Fixtures.Zip("", extra: "foxhound.exe"), _ => Fixtures.Zip("")
    };
    var artifact = Fixtures.DownloadArtifact(bytes);
    if (failure == "size") artifact = artifact with { Size = bytes.Length + 1 };
    if (failure == "digest") artifact = artifact with { Digest = "sha256:" + new string('0', 64) };
    if (failure == "malformed-digest") artifact = artifact with { Digest = "sha256:bad" };
    using var http = Fixtures.Download(bytes);
    await ThrowsAsync(() => new RunnerArtifactValidator(http).PrepareAsync(RunnerDistribution.Foxhound, artifact, temp.Path,
        failure == "cancel" ? new CancellationToken(true) : default));
});
AsyncTest("EXE download without authoritative digest validates PE but does not invent verification", async () =>
{
    using var temp = new Temporary(); var bytes = Fixtures.Exe(2); using var http = Fixtures.Download(bytes);
    var artifact = Fixtures.DownloadArtifact(bytes) with { Name = "leila.exe", Digest = null };
    var hash = await new RunnerArtifactValidator(http).PrepareAsync(RunnerDistribution.Leila, artifact, temp.Path);
    Equal(64, hash.Length); True(artifact.Digest == null);
});

Test("upgrade then rollback preserves saves, cache, config and profile migrations", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    File.WriteAllText(Path.Combine(fixture.Active, "launcher.ini"), "new format");
    fixture.Manager.Rollback();
    Equal("v0.8.2", fixture.Manager.Read().Installed!.Tag);
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    Equal("new format", File.ReadAllText(Path.Combine(fixture.Active, "launcher.ini")));
    fixture.AssertUserData();
    fixture.Manager.Rollback(); Equal("v0.8.3", fixture.Manager.Read().Installed!.Tag);
});
foreach (var point in new[] { "before:Foxhound.exe", "after:Foxhound.exe", "after:victory.exe", "commit" })
Test("transaction restores previous bytes on failure at " + point, () =>
{
    using var fixture = new InstallationFixture();
    var manager = new RunnerInstallation(RunnerDistribution.Foxhound, fixture.Active, fixture.Store,
        value => { if (value == point) throw new IOException("injected disk failure"); });
    Throws(() => manager.Activate(fixture.Payload, Fixtures.Artifact("v0.8.3"), "", "v0.8.2"));
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "victory.exe"))[^1]);
    fixture.AssertUserData(); True(manager.Read().Installed == null);
});
Test("rollback failure retains current version and remains retryable", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    var manager = new RunnerInstallation(RunnerDistribution.Foxhound, fixture.Active, fixture.Store,
        value => { if (value == "after:Foxhound.exe") throw new IOException("injected"); });
    Throws(manager.Rollback); Equal("v0.8.3", manager.Read().Installed!.Tag);
    Equal((byte)2, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    fixture.Manager.Rollback(); Equal("v0.8.2", fixture.Manager.Read().Installed!.Tag); fixture.AssertUserData();
});
Test("tampered backup fails before modifying active binaries", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    var previous = fixture.Manager.Read().Previous!;
    var file = Directory.GetFiles(fixture.Store, "Foxhound.exe", SearchOption.AllDirectories).Single(p => p.Contains(previous.Id));
    File.WriteAllText(file, "corrupt"); Throws(fixture.Manager.Rollback);
    Equal((byte)2, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]); fixture.AssertUserData();
});
Test("Darner rename rollback only replaces owned binaries beside game files", () =>
{
    using var temp = new Temporary(); var active = Path.Combine(temp.Path, "game"); Directory.CreateDirectory(active);
    File.WriteAllBytes(Path.Combine(active, "victory.exe"), Fixtures.Exe(1));
    File.WriteAllText(Path.Combine(active, "game.exe"), "game bytes");
    File.WriteAllText(Path.Combine(active, "config.json"), "migrated settings");
    var payload = Path.Combine(temp.Path, "payload"); Directory.CreateDirectory(payload);
    File.WriteAllBytes(Path.Combine(payload, "darner.exe"), Fixtures.Exe(2));
    var manager = new RunnerInstallation(RunnerDistribution.Darner, active, Path.Combine(temp.Path, "store"));
    manager.Activate(payload, Fixtures.Artifact("new") with { Name = "darner.exe" }, "", "old");
    Equal("darner.exe", manager.Read().Installed!.Executable);
    manager.Rollback(); Equal("victory.exe", manager.Read().Installed!.Executable);
    True(!File.Exists(Path.Combine(active, "darner.exe")));
    Equal("game bytes", File.ReadAllText(Path.Combine(active, "game.exe")));
    Equal("migrated settings", File.ReadAllText(Path.Combine(active, "config.json")));
});
Test("interrupted process recovers on restart before launch", () =>
{
    using var fixture = new InstallationFixture();
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add(typeof(Fixtures).Assembly.Location); start.ArgumentList.Add("interrupt"); start.ArgumentList.Add(fixture.Root);
    using var child = Process.Start(start)!; True(child.WaitForExit(30000)); Equal(91, child.ExitCode);
    Equal((byte)2, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    fixture.Manager.Read();
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "victory.exe"))[^1]); fixture.AssertUserData();
});
Test("installation history is isolated by runner and installation path", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    True(new RunnerInstallation(RunnerDistribution.Foxhound, Path.Combine(fixture.Root, "other"), fixture.Store).Read().Installed == null);
    True(new RunnerInstallation(RunnerDistribution.Leila, fixture.Active, fixture.Store).Read().Installed == null);
});

Test("first installation failure leaves no active executables", () =>
{
    using var fixture = new InstallationFixture();
    File.Delete(Path.Combine(fixture.Active, "Foxhound.exe")); File.Delete(Path.Combine(fixture.Active, "victory.exe"));
    var manager = new RunnerInstallation(RunnerDistribution.Foxhound, fixture.Active, fixture.Store,
        point => { if (point == "commit") throw new IOException("commit failed"); });
    Throws(() => manager.Activate(fixture.Payload, Fixtures.Artifact("v0.8.3"), "", ""));
    True(!File.Exists(Path.Combine(fixture.Active, "Foxhound.exe")));
    True(!File.Exists(Path.Combine(fixture.Active, "victory.exe"))); fixture.AssertUserData();
});
Test("failed snapshot preparation leaves active installation intact", () =>
{
    using var fixture = new InstallationFixture();
    File.Delete(Path.Combine(fixture.Payload, "victory.exe"));
    Throws(fixture.Install);
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]); fixture.AssertUserData();
});
Test("incomplete legacy installation is never offered as a working rollback", () =>
{
    using var fixture = new InstallationFixture(); File.Delete(Path.Combine(fixture.Active, "victory.exe"));
    fixture.Install(); True(fixture.Manager.Read().Previous == null);
});
if (OperatingSystem.IsWindows())
Test("locked executable preserves data and recovery retries after unlock", () =>
{
    using var fixture = new InstallationFixture();
    using (var locked = new FileStream(Path.Combine(fixture.Active, "victory.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        Throws(fixture.Install);
    fixture.Manager.Read();
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]);
    Equal((byte)1, File.ReadAllBytes(Path.Combine(fixture.Active, "victory.exe"))[^1]); fixture.AssertUserData();
});
Test("corrupt recovery journal fails closed", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    var stateFile = Directory.GetFiles(fixture.Store, "state.json", SearchOption.AllDirectories).Single();
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(stateFile)!, "transaction.json"), "broken json");
    Throws(() => fixture.Manager.Read());
    Equal((byte)2, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]); fixture.AssertUserData();
});
AsyncTest("response Content-Length mismatch rejects truncation even without asset size", async () =>
{
    using var temp = new Temporary(); var bytes = Fixtures.Exe(1);
    using var http = new HttpClient(new FakeHttp(_ =>
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentLength = bytes.Length + 1; return response;
    }));
    await ThrowsAsync(() => new RunnerArtifactValidator(http).PrepareAsync(RunnerDistribution.Leila,
        Fixtures.DownloadArtifact(bytes) with { Name = "leila.exe", Size = null, Digest = null }, temp.Path));
});
Test("Leila existing authoritative release-notes digest is retained", () =>
{
    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new[] { Fixtures.Release("v1.0.0", false, name: "leila.exe") }));
    var parsed = RunnerReleaseCatalog.Parse(doc.RootElement, RunnerDistribution.Leila).Single();
    Equal("sha256:c79e0264a17807e407ba15d8a8f05d6329b3418352e32e7afc8fcea902190b08", parsed.Digest);
});
Test("committed transaction with leftover journal does not revert successful activation", () =>
{
    using var fixture = new InstallationFixture(); fixture.Install();
    var state = fixture.Manager.Read();
    var stateFile = Directory.GetFiles(fixture.Store, "state.json", SearchOption.AllDirectories).Single();
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(stateFile)!, "transaction.json"), JsonSerializer.Serialize(new RunnerTransaction
    { Id = state.TransactionId, Before = state.Previous!, AffectedFiles = ["Foxhound.exe", "victory.exe"] }));
    Equal("v0.8.3", fixture.Manager.Read().Installed!.Tag);
    Equal((byte)2, File.ReadAllBytes(Path.Combine(fixture.Active, "Foxhound.exe"))[^1]); fixture.AssertUserData();
});
if (OperatingSystem.IsWindows())
Test("case-insensitive archive names survive snapshot serialization and rollback", () =>
{
    using var fixture = new InstallationFixture();
    File.Move(Path.Combine(fixture.Payload, "Foxhound.exe"), Path.Combine(fixture.Payload, "foxhound.exe"));
    fixture.Install(); fixture.Manager.Rollback(); fixture.Manager.Rollback();
    Equal("v0.8.3", fixture.Manager.Read().Installed!.Tag);
});

var failed = 0;
foreach (var (name, test) in tests)
{
    try { await test(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + ex); }
}
Console.WriteLine($"{tests.Count - failed}/{tests.Count} passed");
return failed == 0 ? 0 : 1;

sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(respond(request)); }
}
sealed class Temporary : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AmericasLauncher-tests-" + Guid.NewGuid().ToString("N"));
    public Temporary() => Directory.CreateDirectory(Path);
    public void Dispose() => Directory.Delete(Path, true);
}
static class Fixtures
{
    public static object Release(string tag, bool pre, bool draft = false, string date = "2026-12-02T00:00:00Z", string name = "foxhound-windows-x64.zip") =>
        new { id = tag.GetHashCode(), tag_name = tag, prerelease = pre, draft, published_at = date, html_url = "https://example.test/releases/" + tag,
            assets = new[] { new { id = 4, name, size = 123, updated_at = date, browser_download_url = "https://example.test/asset", state = "uploaded", digest = (string?)null } } };
    public static ReleaseArtifact Artifact(string tag) => new(1, tag, tag == "v0.8.3", DateTimeOffset.Parse("2026-12-02T00:00:00Z"),
        "https://example.test/release", 2, "foxhound-windows-x64.zip", "https://example.test/file", 123, "2026-12-02T00:00:00Z", "sha256:" + new string('a', 64));
    public static ReleaseArtifact DownloadArtifact(byte[] bytes) => Artifact("v0.8.3") with { Size = bytes.Length, Digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)) };
    public static HttpClient Download(byte[] bytes) => new(new FakeHttp(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }));
    public static byte[] Exe(byte marker)
    {
        var data = new byte[128]; data[0] = 0x4d; data[1] = 0x5a; data[0x3c] = 64; data[64] = 0x50; data[65] = 0x45; data[^1] = marker; return data;
    }
    public static byte[] Zip(string prefix, bool omitVictory = false, bool invalidExe = false, string? extra = null)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] bytes) { using var file = zip.CreateEntry(prefix + name).Open(); file.Write(bytes); }
            Add("Foxhound.exe", invalidExe ? [1, 2, 3] : Exe(2));
            if (!omitVictory) Add("victory.exe", Exe(2));
            if (extra != null) Add(extra, Exe(3));
        }
        return buffer.ToArray();
    }
}
sealed class InstallationFixture : IDisposable
{
    private readonly Temporary _temp = new();
    public string Root => _temp.Path;
    public string Active => Path.Combine(Root, "active");
    public string Store => Path.Combine(Root, "store");
    public string Payload => Path.Combine(Root, "new");
    public RunnerInstallation Manager => new(RunnerDistribution.Foxhound, Active, Store);
    public InstallationFixture()
    {
        Directory.CreateDirectory(Active); Directory.CreateDirectory(Payload);
        foreach (var name in new[] { "Foxhound.exe", "victory.exe" })
        { File.WriteAllBytes(Path.Combine(Active, name), Fixtures.Exe(1)); File.WriteAllBytes(Path.Combine(Payload, name), Fixtures.Exe(2)); }
        foreach (var name in new[] { "saves", "cache", "profiles" })
        { Directory.CreateDirectory(Path.Combine(Active, name)); File.WriteAllText(Path.Combine(Active, name, "user.data"), name); }
        File.WriteAllText(Path.Combine(Active, "launcher.ini"), "original");
    }
    public void Install() => Manager.Activate(Payload, Fixtures.Artifact("v0.8.3"), "", "v0.8.2");
    public void AssertUserData()
    {
        foreach (var name in new[] { "saves", "cache", "profiles" })
            if (File.ReadAllText(Path.Combine(Active, name, "user.data")) != name) throw new Exception("User data changed");
    }
    public void Dispose() => _temp.Dispose();
}
