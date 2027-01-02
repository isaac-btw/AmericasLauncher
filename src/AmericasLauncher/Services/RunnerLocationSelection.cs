// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

// The locations dialog accepts either an individual installation or the shared
// runners folder. Resolve the latter using the same layout as a fresh install.
internal static class RunnerLocationSelection
{
    internal static string? SharedFolder(string selected, string? configuredRoot, RunnerLocationTarget target, bool sharedParent = false)
    {
        if (!RunnerInstallPaths.IsValid(selected)) return null;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected));
        var isShared = sharedParent || Path.GetFileName(root).Equals("Runners", StringComparison.OrdinalIgnoreCase)
            || (RunnerInstallPaths.IsValid(configuredRoot) && root.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredRoot!)), StringComparison.OrdinalIgnoreCase));
        if (!isShared) return null;

        var key = target.Key;
        var id = key.Split(':')[0];
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || Path.GetFileName(id) != id || Path.IsPathRooted(id)) return null;
        string? name = target.Cnf switch
        {
            CnfRunner.Original => "CNF-Larp",
            CnfRunner.Community => "CNF-Larp-Community",
            CnfRunner.Amd => "CNF-Larp-AMD",
            CnfRunner.Gimzzy => "gimzzylarp",
            _ => key switch
            {
                RunnerIds.Bogdy => "victory-bogdy",
                RunnerInstallPaths.BogdyNvidiaKey => "victory-bogdy-nvidia",
                RunnerIds.Suspect => "Suspect",
                RunnerIds.Coroq => "coroq",
                RunnerIds.WingVIn => "wingvin",
                RunnerIds.Mandy => "mandy",
                RunnerIds.Tequila => "tequila-n",
                RunnerIds.FoxHound => "foxhound",
                RunnerIds.MiniXs => "minixs",
                RunnerIds.Lmb => "larp-more-better",
                RunnerIds.Darner => "darner",
                RunnerIds.ReVictory => "revictory",
                RunnerIds.Vodka => "vodka",
                RunnerIds.VodkaContinued => "vodka-continued",
                _ when key.Equals(id + ":source", StringComparison.OrdinalIgnoreCase)
                    || key.Equals(id + ":release", StringComparison.OrdinalIgnoreCase) => id,
                _ => null
            }
        };
        if (name == null) return null;
        var method = key.EndsWith(":source", StringComparison.OrdinalIgnoreCase) ? "source" : "release";
        name = RunnerInstallPaths.SharedName(name);
        var relative = target.SeparateMethodFolder ? Path.Combine(name, method) : name;

        // Prefer a matching installation already inside this root. In particular, older
        // packages may use <runner>\Home instead of the current default layout.
        bool Inside(string path) => RunnerInstallPaths.IsValid(path) && RunnerStoragePolicy.AtOrUnder(path, root)
            && !Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).Equals(root, StringComparison.OrdinalIgnoreCase);
        if (Inside(target.Folder) && RunnerDirectoryDiscovery.Matches(target.Folder, target)) return target.Folder;
        var preferred = Path.Combine(root, relative);
        var candidates = new List<string> { preferred };
        if (key.EndsWith(":source", StringComparison.OrdinalIgnoreCase)) candidates.Add(Path.Combine(root, "sources", id));
        if (key.EndsWith(":release", StringComparison.OrdinalIgnoreCase)) candidates.Add(Path.Combine(root, "releases", id));
        if (!key.Contains(':'))
        {
            var legacy = Path.Combine(root, key);
            candidates.Add(legacy);
            candidates.Add(Path.Combine(legacy, "Home"));
            if (key == RunnerIds.Bogdy) candidates.Add(Path.Combine(root, "VIctoryBogdy"));
            if (key == RunnerInstallPaths.BogdyNvidiaKey) candidates.Add(Path.Combine(root, "victory-bogdy-n"));
        }
        var matches = candidates.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => RunnerDirectoryDiscovery.Matches(path, target)).ToArray();
        if (matches.Length > 1)
            throw new IOException("More than one matching installation was found. Choose the exact runner folder.");
        return matches.Length == 1 ? matches[0] : preferred;
    }
}
