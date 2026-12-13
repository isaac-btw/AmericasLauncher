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

    internal static async Task<int> RunAsync(string source, string runner, string game, string? cache,
        Action<string> log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cache))
        {
            log(@"=== Running scripts\PLAY_AMD.ps1 ===");
            return await ProcessRunner.RunAsync("pwsh.exe", BogdyBuild.PlayArguments(Script(source), runner, game),
                source, log, ct);
        }

        // PLAY_AMD.ps1 clears every VIctory variable and then hardcodes the cache. The native
        // command accepts VICTORY_CACHE_DIR directly. Keep the script's game, data, log and
        // optional codec table locations. Never edit a downloaded script or the user's environment.
        var gameFolder = Path.GetDirectoryName(game)!;
        var image = Path.Combine(gameFolder, "game_scarlett_master.exe");
        if (!File.Exists(image)) throw new FileNotFoundException("Game exe not found.", image);
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in Environment.GetEnvironmentVariables().Keys)
            if (key.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("VICTORY_BCPACK_TABLES", StringComparison.OrdinalIgnoreCase))
                env[key] = null;
        env["VICTORY_GAME_DIR"] = gameFolder;
        env["VICTORY_DATA_DIR"] = Path.Combine(Home, "data");
        env["VICTORY_CACHE_DIR"] = cache;

        var logs = Path.Combine(Home, "logs");
        FolderTransfer.CheckPath(logs);
        Directory.CreateDirectory(logs);
        var path = Path.Combine(logs, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-runtime.log");
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        var writer = TextWriter.Synchronized(output);
        log("Private log: " + path);
        return await ProcessRunner.RunAsync(runner, $"run \"{image}\" --execute", source, line =>
        {
            log(line);
            try { writer.WriteLine(line); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }, ct, env);
    }
}
