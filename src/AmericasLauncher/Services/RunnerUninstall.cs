// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

internal static class RunnerUninstall
{
    private static readonly HashSet<string> PreservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "mods", "saves", "settings", "options.ini", "last-choice.txt"
    };

    internal static string? ManagedChild(string parent, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.IsPathRooted(name))
            return null;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var child = Path.GetFullPath(Path.Combine(root, name));
        return string.Equals(Path.GetDirectoryName(child), root, StringComparison.OrdinalIgnoreCase) ? child : null;
    }

    // Only for verified, dedicated install directories. Keep data folders in place rather than
    // moving them (including any links at preserved paths). Preflight all removal paths first.
    internal static void RemoveManagedInstall(string folder, string? protectedGameFolder = null)
    {
        var root = ValidateRoot(folder);
        if (!string.IsNullOrWhiteSpace(protectedGameFolder))
        {
            var game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(protectedGameFolder));
            if (SameOrInside(game, root) || SameOrInside(root, game))
                throw new IOException("The installation overlaps the base game directory; no files were removed.");
        }
        var files = new List<string>();
        var directories = new List<string>();
        foreach (var path in Directory.EnumerateFileSystemEntries(root))
            PlanRemoval(path, files, directories);

        foreach (var file in files) DeleteFile(file);
        // PlanRemoval lists children before their parents. Never use recursive deletion,
        // so an unexpected new entry cannot be swept up after preflight.
        foreach (var directory in directories) Directory.Delete(directory);
        // Leave the root intact, including when there are no files to preserve.
    }

    // For runners installed in shared folders, never guess what else can be removed.
    internal static void RemoveEntryPoints(string folder, IEnumerable<string> relativePaths)
    {
        var root = ValidateRoot(folder);
        var files = new List<string>();
        foreach (var relative in relativePaths)
        {
            var file = Path.GetFullPath(Path.Combine(root, relative));
            if (Path.IsPathRooted(relative) || !SameOrInside(file, root) || file == root)
                throw new IOException("The launcher entry point is outside the installation folder.");
            for (var parent = Directory.GetParent(file); parent != null &&
                 !string.Equals(parent.FullName, root, StringComparison.OrdinalIgnoreCase); parent = parent.Parent)
            {
                if (Path.Exists(parent.FullName)) CheckedAttributes(parent.FullName);
            }
            if (!Path.Exists(file)) continue;
            if (CheckedAttributes(file).HasFlag(FileAttributes.Directory))
                throw new IOException("Expected a file, not a directory: " + file);
            files.Add(file);
        }
        foreach (var file in files) DeleteFile(file);
    }

    private static string ValidateRoot(string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Directory.GetParent(root) == null)
            throw new IOException("Refusing to uninstall from a drive root.");
        for (DirectoryInfo? current = new(root); current != null; current = current.Parent)
            CheckedAttributes(current.FullName);
        return root;
    }

    private static bool SameOrInside(string path, string directory) =>
        string.Equals(path, directory, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Path.EndsInDirectorySeparator(directory)
            ? directory : directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static FileAttributes CheckedAttributes(string path)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to follow a link during uninstall: " + path);
        return attributes;
    }

    private static bool PlanRemoval(string path, List<string> files, List<string> directories)
    {
        if (PreservedNames.Contains(Path.GetFileName(path))) return false;
        if (!CheckedAttributes(path).HasFlag(FileAttributes.Directory))
        {
            files.Add(path);
            return true;
        }
        var removeDirectory = true;
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            if (!PlanRemoval(entry, files, directories)) removeDirectory = false;
        if (removeDirectory) directories.Add(path);
        return removeDirectory;
    }

    private static void DeleteFile(string path)
    {
        var attributes = CheckedAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReadOnly))
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }
}
