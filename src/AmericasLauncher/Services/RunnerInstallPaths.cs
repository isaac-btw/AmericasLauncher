// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

// Explicit locations take precedence over existing settings and the shared runners directory.
internal static class RunnerInstallPaths
{
    private static IReadOnlyDictionary<string, string> _folders =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal static string SourceKey(string id) => id + ":source";
    internal static string ReleaseKey(string id) => id + ":release";
    internal const string BogdyNvidiaKey = "victory-bogdy-nvidia";

    internal static void Configure(IReadOnlyDictionary<string, string>? folders) =>
        _folders = new Dictionary<string, string>(folders ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);

    internal static string Resolve(string key, string legacy, string? configured = null)
    {
        if (TryGet(key, out var chosen)) return Path.GetFullPath(chosen);
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        return legacy;
    }

    // The shared root contains one folder per runner. Keep an older layout in use
    // when it already exists, so changing the layout never hides an installation.
    internal static string SharedName(string name) => name.ToLowerInvariant() switch
    {
        "victorybogdy" => "victory-bogdy",
        "victory-bogdy-n" => "victory-bogdy-nvidia",
        "cnf-larp" => "CNF-Larp",
        "cnf-larp-community" => "CNF-Larp-Community",
        "cnf-larp-amd" => "CNF-Larp-AMD",
        "suspect" => "Suspect",
        _ => name
    };

    internal static bool HasSharedRoot => IsValid(RunnerService.CustomRunnersRoot);

    internal static string SharedOrExisting(string root, string name, string legacyRelative, string? method = null)
    {
        var preferred = Path.Combine(root, SharedName(name));
        if (method != null) preferred = Path.Combine(preferred, method);
        var legacy = Path.Combine(root, legacyRelative);
        return !Directory.Exists(preferred) && Directory.Exists(legacy) ? legacy : preferred;
    }

    internal static string DefaultDedicated(string legacy)
    {
        if (!HasSharedRoot) return legacy;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(legacy));
        return SharedOrExisting(RunnerService.CustomRunnersRoot, name, name);
    }

    internal static string ProfileDefault(RunnerProfile profile, bool release)
    {
        var legacy = Path.Combine(RunnerService.EffectiveRunnersRoot, release ? "releases" : "sources", profile.Id);
        if (!HasSharedRoot) return legacy;
        var both = profile.Definition.InstallationMethods.Any(m => m.RequiresBuild())
            && profile.Definition.Offers(InstallationKind.GitHubRelease);
        return SharedOrExisting(RunnerService.CustomRunnersRoot, profile.Id,
            Path.Combine(release ? "releases" : "sources", profile.Id), both ? (release ? "release" : "source") : null);
    }

    internal static string ResolveDedicated(string key, string legacy, string? configured = null) =>
        Resolve(key, DefaultDedicated(legacy), configured);

    // Locations used before the shared runners directory applied to dedicated packages.
    internal static string? LegacyDedicated(string key, string dataHome, string localHome) => key switch
    {
        Models.RunnerIds.Bogdy => Path.Combine(localHome, "VIctoryBogdy"),
        BogdyNvidiaKey => Path.Combine(localHome, "victory-bogdy-n"),
        Models.RunnerIds.Suspect => Path.Combine(localHome, "Suspect"),
        Models.RunnerIds.Coroq => Path.Combine(localHome, "coroq"),
        Models.RunnerIds.WingVIn => Path.Combine(localHome, "wingvin"),
        Models.RunnerIds.Tequila => Path.Combine(localHome, "tequila-n"),
        Models.RunnerIds.Lmb => Path.Combine(localHome, "larp-more-better"),
        Models.RunnerIds.MiniXs => Path.Combine(localHome, "minixs"),
        Models.RunnerIds.Vodka => Path.Combine(localHome, "vodka"),
        Models.RunnerIds.VodkaContinued => Path.Combine(localHome, "vodka-continued"),
        Models.RunnerIds.FoxHound => Path.Combine(dataHome, "AmericasLauncher", "foxhound"),
        Models.RunnerIds.Anachronic => Path.Combine(dataHome, "AmericasLauncher", "anachronic"),
        Models.RunnerIds.CnfOriginal => Path.Combine(dataHome, "CNF-Larp"),
        Models.RunnerIds.CnfCommunity => Path.Combine(dataHome, "CNF-Larp-Community"),
        Models.RunnerIds.CnfAmd => Path.Combine(dataHome, "CNF-Larp-AMD"),
        Models.RunnerIds.CnfGimzzy => Path.Combine(localHome, "gimzzylarp"),
        _ => null
    };

    internal static bool IsValid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        try { return Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))) != null; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static bool TryGet(string key, out string path) => _folders.TryGetValue(key, out path!) && IsValid(path);
}
