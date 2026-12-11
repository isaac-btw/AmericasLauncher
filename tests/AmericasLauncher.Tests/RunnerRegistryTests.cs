// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Xunit;

namespace AmericasLauncher.Tests;

public sealed class RunnerRegistryTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "al-reg-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ParseManifestJson_Supports_V1_Array_And_V2_Object_With_Shorthand_Dependencies()
    {
        var v1 = """[{"id":"sandbar","name":"SandBar","gitUrl":"https://github.com/a/b.git","exe":"target\\release\\victory.exe","launchArgs":"play \"{gameExe}\""}]""";
        var v1List = RunnerRegistryService.ParseManifestJson(v1);
        Assert.Single(v1List);
        Assert.Equal("sandbar", v1List[0].Id);

        var v2 = """
            {
              "schemaVersion": 2,
              "runners": [
                {
                  "id": "bogdy",
                  "name": "victory-bogdy",
                  "delivery": "git-build",
                  "repoUrl": "https://github.com/bogdy/VIctory",
                  "dependencies": ["git", "vsbuildtools", "rustup"],
                  "launch": { "mode": "exe-args", "exe": "target\\release\\victory.exe", "args": "run \"{gameExe}\" --execute", "consoleStrategy": "flag" }
                }
              ]
            }
            """;
        var v2List = RunnerRegistryService.ParseManifestJson(v2);
        Assert.Single(v2List);
        Assert.Equal(RunnerDeliveryKind.GitBuild, v2List[0].Delivery);
        Assert.Equal(3, v2List[0].Dependencies.Count);
        Assert.True(v2List[0].SupportsConsole);
        Assert.Equal("https://github.com/bogdy/VIctory", v2List[0].GitUrl);
    }

    [Fact]
    public void ValidateRunnerId_Rejects_Traversal_And_Invalid_Chars()
    {
        Assert.True(RunnerRegistryService.ValidateRunnerId("victory-bogdy_1"));
        Assert.False(RunnerRegistryService.ValidateRunnerId("../evil"));
        Assert.False(RunnerRegistryService.ValidateRunnerId("a/b"));
        Assert.False(RunnerRegistryService.ValidateRunnerId("a\\b"));
        Assert.False(RunnerRegistryService.ValidateRunnerId(""));
    }

    [Fact]
    public void NormalizeRepoUrl_Rejects_NonHttps_And_Strips_Git_Suffix()
    {
        Assert.Equal("https://github.com/foo/bar", RunnerRegistryService.NormalizeRepoUrl("https://github.com/foo/bar.git/"));
        Assert.Throws<ArgumentException>(() => RunnerRegistryService.NormalizeRepoUrl("http://github.com/foo/bar"));
    }

    [Fact]
    public void Add_And_Remove_UserRunner_Persists_And_Merges_With_BuiltIn()
    {
        Directory.CreateDirectory(_tempDir);
        var builtIn = Path.Combine(_tempDir, "runners.json");
        var userPath = Path.Combine(_tempDir, "custom-runners.json");
        File.WriteAllText(builtIn, """{"schemaVersion":2,"runners":[{"id":"sandbar","name":"SandBar","gitUrl":"https://github.com/a/b.git","exe":"victory.exe"}]}""");

        var custom = RunnerRegistryService.CreateFromRepoUrl("MiniVI", "https://github.com/MiniVI/MiniVI.git", RunnerDeliveryKind.GitBuild, "minivi");
        RunnerRegistryService.AddOrUpdateUserRunner(userPath, custom);

        var merged = RunnerRegistryService.LoadProfiles(builtIn, userPath, includeUserRunners: true);
        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, p => p.Id == "minivi" && p.IsUserDefined && !p.IsCustom);

        Assert.True(RunnerRegistryService.RemoveUserRunner(userPath, "minivi"));
        var afterRemove = RunnerRegistryService.LoadProfiles(builtIn, userPath, includeUserRunners: true);
        Assert.Single(afterRemove);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2,\"runners\":[{\"id\":\"keep-me\",")]   // truncated
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{\"runnrs\":[{\"id\":\"keep-me\"}]}")]                        // valid JSON, not a runner list
    [InlineData("[{\"id\":\"keep-me\"},{\"name\":\"entry without an id\"}]")]    // an entry that a save would drop
    public void AddOrUpdateUserRunner_Does_Not_Overwrite_Malformed_Data(string malformed)
    {
        Directory.CreateDirectory(_tempDir);
        var userPath = Path.Combine(_tempDir, "custom-runners.json");
        File.WriteAllText(userPath, malformed);
        var added = RunnerRegistryService.CreateFromRepoUrl("New", "https://github.com/a/b", id: "new");

        var error = Assert.Throws<InvalidDataException>(() => RunnerRegistryService.AddOrUpdateUserRunner(userPath, added));

        var backup = Assert.Single(Directory.GetFiles(_tempDir, "custom-runners.json.corrupt.*.bak"));
        Assert.Equal(malformed, File.ReadAllText(backup));
        Assert.Contains(backup, error.Message);
        Assert.False(File.Exists(userPath));
    }

    [Fact]
    public void AddOrUpdateUserRunner_Leaves_An_Unreadable_File_Untouched()
    {
        Directory.CreateDirectory(_tempDir);
        var userPath = Path.Combine(_tempDir, "custom-runners.json");
        const string original = """[{"id":"keep-me"}]""";
        File.WriteAllText(userPath, original);
        var added = RunnerRegistryService.CreateFromRepoUrl("New", "https://github.com/a/b", id: "new");

        using (new FileStream(userPath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => RunnerRegistryService.AddOrUpdateUserRunner(userPath, added));

        Assert.Equal(original, File.ReadAllText(userPath));
    }

    [Fact]
    public void LoadProfiles_Keeps_BuiltIns_And_Reports_A_Malformed_User_File()
    {
        Directory.CreateDirectory(_tempDir);
        var builtIn = Path.Combine(_tempDir, "runners.json");
        var userPath = Path.Combine(_tempDir, "custom-runners.json");
        File.WriteAllText(builtIn, """[{"id":"sandbar","name":"SandBar"}]""");
        File.WriteAllText(userPath, "{ truncated");
        var errors = new List<string>();

        var profiles = RunnerRegistryService.LoadProfiles(builtIn, userPath, reportError: errors.Add);

        Assert.Equal("sandbar", Assert.Single(profiles).Id);
        Assert.Contains(".corrupt.", Assert.Single(errors));
    }
}
