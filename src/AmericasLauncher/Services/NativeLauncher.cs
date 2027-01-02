// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Finds the launcher a runner ships for itself. Most name it after the runner's executable: vodka.exe has
/// vodka-launcher.exe beside it. Nothing looser is accepted, because a runner can live in the game folder,
/// next to launchers that are not its own.
/// </summary>
internal static class NativeLauncher
{
    // Launchers that do not follow the naming above. WingVIn.exe opens its launcher when it gets no arguments.
    private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [RunnerIds.Coroq] = "Coroq.exe",
        [RunnerIds.WingVIn] = "WingVIn.exe",
    };

    /// <summary>The launcher's full path, or null when the runner is not installed or ships none.</summary>
    public static string? Find(string runnerId, string? runnerExe)
    {
        if (string.IsNullOrWhiteSpace(runnerExe) || !File.Exists(runnerExe)) return null;
        var folder = Path.GetDirectoryName(Path.GetFullPath(runnerExe))!;
        // Coroq keeps its engine in the native folder, one level below the launcher.
        if (Path.GetFileName(folder).Equals("native", StringComparison.OrdinalIgnoreCase))
            folder = Path.GetDirectoryName(folder)!;
        var name = KnownNames.GetValueOrDefault(runnerId) ?? Path.GetFileNameWithoutExtension(runnerExe) + "-launcher.exe";
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }
}
