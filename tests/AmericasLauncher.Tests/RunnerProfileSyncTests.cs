// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Xunit;

namespace AmericasLauncher.Tests;

public sealed class RunnerProfileSyncTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "al-prof-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ApplyBeforeLaunch_Writes_OptionsIni_And_SettingsIni_Preserving_Comments()
    {
        Directory.CreateDirectory(_tempDir);
        var optionsPath = Path.Combine(_tempDir, "options.ini");
        File.WriteAllText(optionsPath, "# User options\n[memory]\nother = 1\n");

        var titleDir = Path.Combine(_tempDir, "data", "TITLE1");
        Directory.CreateDirectory(titleDir);
        var settingsPath = Path.Combine(titleDir, "settings.ini");
        File.WriteAllText(settingsPath, "[picture]\nresolution = 2560x1440\n");

        var runner = new RunnerProfile
        {
            Id = "sandbar",
            Name = "SandBar",
            Config = new RunnerConfigSpec { OptionsFile = "options.ini", SupportsRtToggle = true }
        };
        var profile = new RunnerLaunchProfile
        {
            ConsoleTarget = "series-x",
            StreamBudgetMb = 6144,
            WaveLanes = "64",
            RayTracing = "off",
            SyncIniBeforeLaunch = true
        };

        var logs = new List<string>();
        RunnerProfileSyncService.ApplyBeforeLaunch(runner, profile, _tempDir, titleDir, logs.Add);

        var options = IniDocument.Load(optionsPath);
        Assert.Equal("6144", options.Get("memory", "stream_budget"));
        Assert.Equal("1", options.Get("memory", "other"));
        Assert.Equal("64", options.Get("gpu", "wave_lanes"));
        Assert.Equal("off", options.Get("graphics", "ray_tracing"));
        Assert.Equal("series-x", options.Get("console", "target"));
        Assert.Contains("# User options", File.ReadAllText(optionsPath));

        var settings = IniDocument.Load(settingsPath);
        Assert.Equal("2560x1440", settings.Get("picture", "resolution"));
        Assert.Equal("off", settings.Get("untested", "rt_lod_light_shadows"));
        Assert.Equal("off", settings.Get("untested", "rt_dynamic_shadows"));
        Assert.Equal(2, logs.Count);
    }

    [Fact]
    public void ApplyBeforeLaunch_Is_NoOp_When_Sync_Disabled_Or_All_Defaults()
    {
        Directory.CreateDirectory(_tempDir);
        var runner = new RunnerProfile { Id = "sandbar", Name = "SandBar" };
        var disabled = new RunnerLaunchProfile { StreamBudgetMb = 4096, SyncIniBeforeLaunch = false };

        RunnerProfileSyncService.ApplyBeforeLaunch(runner, disabled, _tempDir, null, _ => { });
        Assert.False(File.Exists(Path.Combine(_tempDir, "options.ini")));

        var defaultsOnly = new RunnerLaunchProfile { SyncIniBeforeLaunch = true };
        RunnerProfileSyncService.ApplyBeforeLaunch(runner, defaultsOnly, _tempDir, null, _ => { });
        Assert.False(File.Exists(Path.Combine(_tempDir, "options.ini")));
    }
}
