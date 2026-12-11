// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Console;

namespace AmericasLauncher.Services;

/// <summary>
/// Helpers for safe process argument formatting, collision-free temp files,
/// CNF script pause detection, and off-UI-thread zip extraction with path-traversal guards.
/// </summary>
public static partial class ProcessLaunchHelper
{
    [GeneratedRegex(@"^exit\s+-?\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExitCodeLineRegex();

    public static string FormatLaunchArguments(string template, string gameFolder, string gameExe, string? extraArgs = null)
    {
        var args = template ?? "";
        var extra = (extraArgs ?? "").Trim();
        if (extra.Length > 0) args = string.IsNullOrWhiteSpace(args) ? extra : args.TrimEnd() + " " + extra;

        return args
            .Replace("{gameFolder}", (gameFolder ?? "").TrimEnd('\\', '/'))
            .Replace("{gameExe}", gameExe ?? "");
    }

    public static string CreateTempFilePath(string prefix, string extension)
    {
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        return Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}{ext}");
    }

    private static readonly object StdHandleLock = new();

    /// <summary>
    /// Starts the process with stdout and stderr appended straight to the file. No pipe runs through the launcher,
    /// so a slow launcher never blocks the game, and the game keeps running and logging when the launcher closes.
    /// Standard input stays redirected, for the box under the log.
    /// </summary>
    public static bool StartWithOutputToFile(Process process, string logPath)
    {
        process.StartInfo.RedirectStandardInput = true;
        process.StartInfo.RedirectStandardOutput = false;
        process.StartInfo.RedirectStandardError = false;
        using var file = new FileStream(logPath, FileMode.Append, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete | FileShare.Inheritable);
        var log = new HANDLE(file.SafeFileHandle.DangerousGetHandle());

        // Process cannot redirect to a file itself. With only stdin redirected it hands the child this process's own
        // stdout and stderr, so those point at the file while the child starts.
        lock (StdHandleLock)
        {
            var output = PInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE);
            var error = PInvoke.GetStdHandle(STD_HANDLE.STD_ERROR_HANDLE);
            PInvoke.SetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE, log);
            PInvoke.SetStdHandle(STD_HANDLE.STD_ERROR_HANDLE, log);
            try { return process.Start(); }
            finally
            {
                PInvoke.SetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE, output);
                PInvoke.SetStdHandle(STD_HANDLE.STD_ERROR_HANDLE, error);
            }
        }
    }

    /// <summary>
    /// Runs a check on a process that may be the game. A game run as administrator cannot be inspected (access
    /// denied), so that counts as running. A process that exited during the check does not.
    /// </summary>
    public static bool IsRunningOrUnreadable(Func<bool> isGame)
    {
        try { return isGame(); }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException) { return true; }
        catch (InvalidOperationException) { return false; }
    }

    public static string BuildSafeCmdInvocation(string scriptPath) =>
        $"/d /c \"\"{scriptPath}\"\"";

    /// <summary>
    /// Detects the end-of-run sentinel lines emitted by CNF batch scripts ("exit 0" or Windows pause prompt
    /// "Press any key to continue...") without matching arbitrary game log lines that mention "press any key".
    /// </summary>
    public static bool IsCnfScriptPauseLine(string plainLine)
    {
        var t = (plainLine ?? "").Trim();
        if (t.Length == 0) return false;
        if (ExitCodeLineRegex().IsMatch(t)) return true;
        return t.StartsWith("Press any key to continue", StringComparison.OrdinalIgnoreCase);
    }

    public static Task<int> ExtractZipSafeAsync(
        string zipPath,
        string destinationDir,
        Func<string, bool>? skipIfExists = null,
        string? stripPrefix = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(destinationDir);
            var root = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
            var normalizedPrefix = (stripPrefix ?? "").Replace('\\', '/').TrimStart('/');
            var count = 0;

            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (normalizedPrefix.Length > 0)
                {
                    if (!rel.StartsWith(normalizedPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    rel = rel[normalizedPrefix.Length..];
                }
                if (rel.Length == 0) continue;

                var target = Path.GetFullPath(Path.Combine(destinationDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("unsafe path in the zip: " + entry.FullName);

                if (rel.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                if (skipIfExists != null && skipIfExists(rel) && File.Exists(target))
                    continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
                count++;
            }

            return count;
        }, ct);
    }
}
