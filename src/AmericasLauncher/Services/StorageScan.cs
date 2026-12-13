// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Enumeration;

namespace AmericasLauncher.Services;

internal enum FolderState { Missing, Available, Unavailable, Linked }
internal readonly record struct StorageSize(FolderState State, long Bytes = 0);

/// <summary>One refresh, measured child folders first. A runner can contain its cache,
/// which in turn can contain a separately displayed pipeline cache.</summary>
internal sealed class StorageScan(CancellationToken cancellationToken = default)
{
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);

    private static bool ReadError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    // Directory.Exists returns false for both a missing path and a failed access check.
    private static FolderState RootState(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return FolderState.Missing;
        try
        {
            var attributes = File.GetAttributes(folder);
            if ((attributes & FileAttributes.Directory) == 0) return FolderState.Unavailable;
            return (attributes & FileAttributes.ReparsePoint) != 0 ? FolderState.Linked : FolderState.Available;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // An offline drive or share does not prove that the runner is missing.
            return Directory.Exists(Path.GetPathRoot(Path.GetFullPath(folder))) ? FolderState.Missing : FolderState.Unavailable;
        }
        catch (Exception ex) when (ReadError(ex)) { return FolderState.Unavailable; }
    }

    // A working junction or symbolic link can be opened like any other runner folder.
    // Reading attributes alone can succeed even when Windows denies directory listing.
    internal static FolderState CheckFolder(string folder)
    {
        var state = RootState(folder);
        if (state is not (FolderState.Available or FolderState.Linked)) return state;
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder).Any();
            return FolderState.Available;
        }
        catch (Exception ex) when (ReadError(ex)) { return FolderState.Unavailable; }
    }

    internal StorageSize Measure(string folder, Func<string, FolderState>? checkInstallation = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Never read installation markers or measure a linked root on behalf of cleanup.
        var state = RootState(folder);
        if (state == FolderState.Available && checkInstallation != null) state = checkInstallation(folder);
        if (state != FolderState.Available) return new(state);
        try
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (_sizes.TryGetValue(path, out var known)) return new(FolderState.Available, known);

            // Windows already returns the file size with each directory entry. Asking for
            // FileInfo.Length by name would make another filesystem request for every file.
            long total = 0;
            var files = new FileSystemEnumerable<long>(path, static (ref FileSystemEntry entry) => entry.Length,
                new EnumerationOptions
                {
                    RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
                    // A partial count is unsafe to display as the size of a deletable folder.
                    IgnoreInaccessible = false, BufferSize = 64 * 1024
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
            return new(FolderState.Available, total);
        }
        catch (Exception ex) when (ReadError(ex))
        {
            // Discard incomplete results. Other rows can still be measured.
            return new(FolderState.Unavailable);
        }
    }
}
