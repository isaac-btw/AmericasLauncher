// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>Pass locations only to the process using them. Never change the Windows user environment.</summary>
internal static class RunnerCache
{
    internal const string Darner = "nvidia";
    internal const string MiniXs = "minixs";
    internal const string ReVIctory = "revictory";

    internal static string SourceKey(string id) => id == "vodka" ? "LARP_CACHE_DIR" : "VICTORY_CACHE_DIR";

    internal static void ApplySource(string id, IDictionary<string, string?> env, string? folder)
    {
        // Launch Options and the selected preset have priority, including an explicit unset.
        if (!string.IsNullOrWhiteSpace(folder)) env.TryAdd(SourceKey(id), folder);
        if (id == "vodka" && (Paths.IsPortable || !string.IsNullOrWhiteSpace(RunnerService.VodkaRoot)))
        {
            env.TryAdd("LARP_CACHE_DIR", Path.Combine(RunnerService.VodkaRootDirectory, "cache"));
            env.TryAdd("LARP_DATA_DIR", Path.Combine(RunnerService.VodkaRootDirectory, "data"));
        }
        if (Paths.IsPortable || !string.IsNullOrWhiteSpace(RunnerService.CustomCacheRoot))
            env.TryAdd("VICTORY_CACHE_DIR", RunnerService.PipelineCacheDir);
    }

    internal static Dictionary<string, string?> ForRelease(AppConfig config, string id)
    {
        var env = new Dictionary<string, string?>();
        var folder = config.RunnerCacheFolders.GetValueOrDefault(id);
        if (id == Darner)
        {
            if (!string.IsNullOrWhiteSpace(folder))
            {
                env["DARNER_CACHE_DIR"] = folder;
                env["VICTORY_CACHE_DIR"] = folder; // old VIctory-based builds
            }
            if (!string.IsNullOrWhiteSpace(config.DarnerPipelineFolder))
                env["DARNER_PIPELINE_CACHE_DIR"] = config.DarnerPipelineFolder;
        }
        else if (id == MiniXs)
        {
            env["VICTORY_HOME"] = MiniXsService.Dir;
            env["VICTORY_DATA_DIR"] = Path.Combine(MiniXsService.Dir, "data");
            env["VICTORY_CACHE_DIR"] = folder ?? Path.Combine(MiniXsService.Dir, "cache");
            // Current Larp-based builds use LARP_CACHE_DIR. Keep the old release's choice when unset.
            if (!string.IsNullOrWhiteSpace(folder)) env["LARP_CACHE_DIR"] = folder;
        }
        else if (id == ReVIctory && !string.IsNullOrWhiteSpace(folder))
            env["VICTORY_CACHE_DIR"] = folder;
        return env;
    }
}
