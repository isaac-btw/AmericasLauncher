using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace AmericasLauncher.Services;

internal static class AutoSaveProfiles
{
    internal static void Activate(string saves, string profileRoot, string? currentProfile, string nextProfile, string zipPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saves);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(nextProfile);
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);

        if (string.Equals(currentProfile, nextProfile, StringComparison.OrdinalIgnoreCase))
            return;

        Snapshot(saves, profileRoot, currentProfile);

        var profile = ProfilePath(profileRoot, nextProfile);
        if (Directory.Exists(profile))
            ReplaceDirectory(profile, saves);
        else
            ReplaceWithArchive(zipPath, saves);
    }

    internal static void Snapshot(string saves, string profileRoot, string? profile)
    {
        if (string.IsNullOrWhiteSpace(profile))
            return;
        if (!Directory.Exists(saves))
            throw new DirectoryNotFoundException("The active saves folder no longer exists: " + saves);

        var destination = ProfilePath(profileRoot, profile);
        var staging = destination + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            CopyDirectory(saves, staging);
            CommitStagedDirectory(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }

    private static string ProfilePath(string profileRoot, string profile)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile.ToUpperInvariant())));
        return Path.Combine(profileRoot, key);
    }

    private static void ReplaceWithArchive(string zipPath, string saves)
    {
        var staging = saves + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            ExtractArchive(zipPath, staging);
            CommitStagedDirectory(staging, saves);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }

    private static void ExtractArchive(string zipPath, string staging)
    {
        Directory.CreateDirectory(staging);
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        var files = 0;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = name["saves/".Length..];
            if (relative.Length == 0)
                continue;
            var target = Path.GetFullPath(Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe path in the save: " + entry.FullName);

            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            files++;
        }

        if (files == 0)
            throw new InvalidDataException("The save zip has no saves folder.");
    }

    private static void ReplaceDirectory(string source, string destination)
    {
        var staging = destination + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            CopyDirectory(source, staging);
            CommitStagedDirectory(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }

    private static void CommitStagedDirectory(string staging, string destination)
    {
        var parent = Path.GetDirectoryName(destination)
            ?? throw new IOException("The saves folder has no parent directory.");
        Directory.CreateDirectory(parent);
        var backup = destination + "." + Guid.NewGuid().ToString("N") + ".old";

        if (Directory.Exists(destination))
            Directory.Move(destination, backup);
        try
        {
            Directory.Move(staging, destination);
        }
        catch
        {
            if (Directory.Exists(backup) && !Directory.Exists(destination))
                Directory.Move(backup, destination);
            throw;
        }

        if (Directory.Exists(backup))
            Directory.Delete(backup, true);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)), true);
    }
}
