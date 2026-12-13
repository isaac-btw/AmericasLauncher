// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

internal static class BogdyLaunch
{
    internal static string Home => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VIctoryBogdy");

    internal static string Script(string source) => Path.Combine(source, "scripts", "PLAY_AMD.ps1");

    // Older checkouts without the script use the regular VIctory launch path.
    internal static bool UsesPrivateCache(string source) => !Directory.Exists(source) || File.Exists(Script(source));

    internal static Task<int> RunAsync(string source, string runner, string game, string? cache,
        Action<string> log, CancellationToken ct)
    {
        log(@"=== Running scripts\PLAY_AMD.ps1 ===");
        var args = BogdyBuild.PlayArguments(Script(source), runner, game, cache);
        return ProcessRunner.RunAsync("pwsh.exe", args, source, log, ct);
    }
}
