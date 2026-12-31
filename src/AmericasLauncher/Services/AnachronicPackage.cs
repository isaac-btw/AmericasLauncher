// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;

namespace AmericasLauncher.Services;

/// <summary>
/// Anachronic's folder holds its program files and everything the player has: saves ("data", "data-series-s"),
/// settings, mods and about 20 GB of prepared shaders. An update may only replace files that are in the zip.
/// </summary>
internal static class AnachronicPackage
{
    internal const string Exe = "Anachronic.exe";

    // Each release also has the source zip and a checksum file. Release 1.0.0 has another layout
    // (vodka.exe) and no zip of this name.
    internal static bool IsProgramZip(string name, string tag) =>
        tag.Length > 0 && string.Equals(name, $"Anachronic-{tag.TrimStart('v', 'V')}.zip", StringComparison.OrdinalIgnoreCase);

    internal static void Install(string archive, string target, params string[] protectedPaths) =>
        FoxHoundPackage.InstallRunner("Anachronic", Exe, archive, target, protectedPaths);

    /// <summary>True while Anachronic's launcher, the game or its shader step runs from this folder.</summary>
    internal static bool IsRunningFrom(string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        foreach (var name in new[] { "Anachronic", "hustler", "shadermaker", "larp" })
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        if (process.MainModule?.FileName?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // It ended, or it belongs to another user.
                    }
                }
        return false;
    }

    /// <summary>
    /// Moves the installation into an empty folder on the same drive, where every move is a rename.
    /// If one fails, what was already moved goes back.
    /// </summary>
    internal static void Move(string source, string target)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if ((target + Path.DirectorySeparatorChar).StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a folder outside the current one.");
        if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a folder on the same drive. For another drive, copy the folder yourself and choose it here afterwards.");
        Directory.CreateDirectory(target);
        if (Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("Choose an empty folder.");

        var moved = new Stack<(string From, string To)>();
        try
        {
            foreach (var entry in new DirectoryInfo(source).GetFileSystemInfos())
            {
                var to = Path.Combine(target, entry.Name);
                Directory.Move(entry.FullName, to);   // renames files too
                moved.Push((to, entry.FullName));
            }
        }
        catch
        {
            while (moved.TryPop(out var step)) Directory.Move(step.From, step.To);
            throw;
        }
    }
}
