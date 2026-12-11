// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Syncs per-runner <see cref="RunnerLaunchProfile"/> settings (stream_budget, wave_lanes,
/// Ray Tracing, console target) into options.ini and settings.ini cleanly via <see cref="IniDocument"/>.
/// </summary>
public static class RunnerProfileSyncService
{
    public static void ApplyBeforeLaunch(
        RunnerProfile runner,
        RunnerLaunchProfile? profile,
        string runnerBaseDir,
        string? titleDataDir,
        Action<string> log)
    {
        if (profile == null || !profile.SyncIniBeforeLaunch || !profile.HasIniOverrides)
            return;

        if (!string.IsNullOrWhiteSpace(runnerBaseDir))
        {
            var optionsName = string.IsNullOrWhiteSpace(runner.Config?.OptionsFile)
                ? "options.ini"
                : runner.Config!.OptionsFile;
            var optionsPath = Path.IsPathRooted(optionsName)
                ? optionsName
                : Path.Combine(runnerBaseDir, optionsName);

            var doc = IniDocument.Load(optionsPath);
            var changed = false;

            if (profile.StreamBudgetMb is int mb && mb > 0)
            {
                doc.Set("memory", "stream_budget", mb.ToString());
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(profile.WaveLanes))
            {
                doc.Set("gpu", "wave_lanes", profile.WaveLanes.Trim());
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(profile.RayTracing) &&
                !string.Equals(profile.RayTracing, "default", StringComparison.OrdinalIgnoreCase))
            {
                doc.Set("graphics", "ray_tracing", profile.RayTracing.Trim().ToLowerInvariant());
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(profile.ConsoleTarget) &&
                !string.Equals(profile.ConsoleTarget, "default", StringComparison.OrdinalIgnoreCase))
            {
                doc.Set("console", "target", profile.ConsoleTarget.Trim().ToLowerInvariant());
                changed = true;
            }

            if (changed)
            {
                doc.SaveAtomic(optionsPath);
                log($"Launch profile synced to {optionsPath}.");
            }
        }

        if (!string.IsNullOrWhiteSpace(titleDataDir) && Directory.Exists(titleDataDir) &&
            !string.IsNullOrWhiteSpace(profile.RayTracing) &&
            !string.Equals(profile.RayTracing, "default", StringComparison.OrdinalIgnoreCase))
        {
            var settingsPath = Path.Combine(titleDataDir, "settings.ini");
            var settingsDoc = IniDocument.Load(settingsPath);
            var rtValue = string.Equals(profile.RayTracing, "off", StringComparison.OrdinalIgnoreCase) ? "off" : "on";
            settingsDoc.Set("untested", "rt_lod_light_shadows", rtValue);
            settingsDoc.Set("untested", "rt_dynamic_shadows", rtValue);
            settingsDoc.SaveAtomic(settingsPath);
            log($"Ray tracing ({rtValue}) synced to {settingsPath}.");
        }
    }
}
