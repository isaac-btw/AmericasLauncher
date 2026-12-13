// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>BUILD_AMD.ps1 publishes a separate directory for every successful build, including its shaders.</summary>
internal static class BogdyBuild
{
    public static string? OutputDirectory(string line)
    {
        if (line.StartsWith("BUILT=", StringComparison.Ordinal)) return line["BUILT=".Length..].Trim();
        if (line.StartsWith("APPLICATION_BUILD=", StringComparison.Ordinal)) return line["APPLICATION_BUILD=".Length..].Trim();
        return null;
    }

    // Only accept this build's reported directory directly under build\artifacts. An old timestamped build
    // (or the old target\release\victory.exe) must never make a failed or incomplete build look successful.
    public static string? RelativeExe(string source, string? output)
    {
        if (string.IsNullOrWhiteSpace(output) || !Path.IsPathFullyQualified(output)) return null;
        try
        {
            var artifacts = new DirectoryInfo(Path.Combine(source, "build", "artifacts"));
            var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(output));
            if (!artifacts.FullName.Equals(folder.Parent?.FullName, StringComparison.OrdinalIgnoreCase)) return null;
            var exe = new FileInfo(Path.Combine(folder.FullName, "victory-amd.exe"));
            if (!exe.Exists || exe.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || artifacts.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || artifacts.Parent!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return Path.GetRelativePath(source, exe.FullName);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    internal const string DefaultCacheName = "bogdy-cache";

    // engine/v1 takes -CacheDirectory. Earlier PLAY_AMD scripts used a fixed private cache.
    // Inspect only the script's own parameter list, without loading or executing the checkout.
    internal static (string Name, bool Selectable) PlayCache(string script)
    {
        try
        {
            if (!File.Exists(script)) return (DefaultCacheName, false);
            using var reader = File.OpenText(script);
            var buffer = new char[16 * 1024];
            var start = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
            // Comments and string defaults can contain parameter names and parentheses.
            var code = Regex.Replace(start, @"(?s:<#.*?#>)|#[^\r\n]*|'(?:''|[^'])*'|""(?:`.|[^""`])*""", " ", options);
            var header = Regex.Match(code, @"\A\s*(?:\[CmdletBinding\([^\]]*\)\]\s*)?param\s*\((?<args>(?:[^()]|\([^()]*\))*)\)", options);
            if (header.Success && Regex.IsMatch(header.Groups["args"].Value,
                @"(?:^|,)\s*(?:\[[^\]]+\]\s*)*\$CacheDirectory\s*(?:,|=|$)", options))
                return (DefaultCacheName, true);
            if (code.Contains("$env:VICTORY_CACHE_DIR", StringComparison.OrdinalIgnoreCase))
                return ("cache", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (DefaultCacheName, false);
    }

    public static string PlayArguments(string script, string executable, string gameExe, string? cache = null)
    {
        var args = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Executable \"{executable}\" " +
            $"-GameDirectory \"{Path.Combine(Path.GetDirectoryName(gameExe)!, ".")}\"";
        if (string.IsNullOrWhiteSpace(cache) || !PlayCache(script).Selectable) return args;
        if (cache.Contains('"')) throw new ArgumentException("Invalid cache folder.");
        return args + $" -CacheDirectory \"{Path.TrimEndingDirectorySeparator(cache)}\"";
    }
}
