// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

/// <summary>Move a group of dedicated folders, or individual executables in a shared game folder.
/// Do not publish the new location until every move and the settings write have succeeded.</summary>
internal static class FolderMigration
{
    internal sealed record Part(string From, string To, bool SingleFile = false);

    internal static string Full(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\", StringComparison.Ordinal)
            || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new IOException("Choose an absolute folder path.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        FolderTransfer.CheckPath(full);
        return full;
    }

    internal static bool Overlap(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        var left = Path.GetFullPath(a).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var right = Path.GetFullPath(b).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return left.StartsWith(right, StringComparison.OrdinalIgnoreCase)
            || right.StartsWith(left, StringComparison.OrdinalIgnoreCase);
    }

    // Check the entire plan before touching even the first source. Recheck the destination at publication.
    private static long[] Prepare(IReadOnlyList<Part> parts)
    {
        var sizes = new long[parts.Count];
        var paths = new List<string>();
        for (var i = 0; i < parts.Count; i++)
        {
            var item = parts[i];
            foreach (var path in new[] { item.From, item.To })
            {
                var full = Full(path);
                if (paths.Any(other => Overlap(full, other)))
                    throw new IOException("Choose a folder outside the current folder.");
                paths.Add(full);
            }
            if (File.Exists(item.To) || (Directory.Exists(item.To)
                && (item.SingleFile || Directory.EnumerateFileSystemEntries(item.To).Any())))
                throw new IOException("The destination is already in use: " + item.To);
            sizes[i] = item.SingleFile ? new FileInfo(item.From).Length : FolderTransfer.Measure(item.From);
        }
        return sizes;
    }

    internal static async Task<string?> RunAsync(IReadOnlyList<Part> parts, Action save,
        IProgress<(long Done, long Total)> progress)
    {
        var sizes = await Task.Run(() => Prepare(parts));
        var total = sizes.Sum();
        var complete = new List<Part>();
        var warnings = new List<string>();
        long done = 0;
        try
        {
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var size = sizes[i];
                var offset = done;
                var report = new Progress<(long Done, long Total)>(p => progress.Report((offset + p.Done, total)));
                try
                {
                    await Task.Run(() =>
                    {
                        FolderTransfer.CheckPath(part.To);
                        Directory.CreateDirectory(Path.GetDirectoryName(part.To)!);
                        if (part.SingleFile) File.Move(part.From, part.To);
                        else FolderTransfer.Move(part.From, part.To, report, size, allowEmpty: true);
                    });
                    complete.Add(part);
                }
                catch (FolderTransfer.LeftoverException ex)
                {
                    // The new copy is complete. Never overwrite the partial original on rollback.
                    warnings.Add(ex.Message);
                }
                done += size;
                progress.Report((done, total));
            }
            save();
        }
        catch (Exception failure)
        {
            foreach (var part in complete.AsEnumerable().Reverse())
            {
                try
                {
                    await Task.Run(() =>
                    {
                        if (part.SingleFile) File.Move(part.To, part.From);
                        else FolderTransfer.Move(part.To, part.From, new Progress<(long, long)>(), 0);
                    });
                }
                catch (Exception ex)
                {
                    warnings.Add($"Check both folders before trying again.\n{part.From}\n{part.To}\n{ex.Message}");
                }
            }
            if (warnings.Count == 0) throw;
            throw new IOException(failure.Message + "\n\n" + string.Join("\n", warnings), failure);
        }
        return warnings.Count == 0 ? null : string.Join("\n", warnings);
    }
}
