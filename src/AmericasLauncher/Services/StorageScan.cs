// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Enumeration;

namespace AmericasLauncher.Services;

/// <summary>One refresh, measured child folders first. A runner can contain its cache,
/// which in turn can contain a separately displayed pipeline cache.</summary>
internal sealed class StorageScan(CancellationToken cancellationToken = default)
{
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);

    internal long? Measure(string folder)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(folder)) return null;
        try
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (_sizes.TryGetValue(path, out var known)) return known;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;

            // Windows already returns the file size with each directory entry. Asking for
            // FileInfo.Length by name would make another filesystem request for every file.
            long total = 0;
            var files = new FileSystemEnumerable<long>(path, static (ref FileSystemEntry entry) => entry.Length,
                new EnumerationOptions
                {
                    RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = true, BufferSize = 64 * 1024
                })
            {
                ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory,
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!_sizes.TryGetValue(entry.ToFullPath(), out var bytes)) return true;
                    total += bytes;
                    return false;
                }
            };
            foreach (var length in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                total += length;
            }
            _sizes[path] = total;
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A disconnected drive or a disappearing folder must not interrupt the other rows.
            return null;
        }
    }
}
