// SPDX-License-Identifier: GPL-2.0-only
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace AmericasLauncher.Services;

/// <summary>
/// GTA Kaunas 2 (pauliusmed/gta-kaunas-2), the Lithuanian translation. Its release zip also carries an installer
/// script, artwork and source, which are not copied. The runner needs only two files: mods/lt_hook.dll and
/// packs/lt_ui.bin. The package checks GitHub's SHA-256, both files, and replaces only those two files in a runner.
/// </summary>
internal sealed class GtaKaunasPackage : IDisposable
{
    internal const string Repo = "pauliusmed/gta-kaunas-2";
    private const string HookEntry = "mods/lt_hook.dll";
    private const string PackEntry = "packs/lt_ui.bin";
    private const string HookName = "lt_hook.dll";
    private const string PackName = "lt_ui.bin";
    private const long MaxExpanded = 64L * 1024 * 1024;
    private readonly List<Part> _parts = new();
    private readonly string _modsDir;

    private sealed record Part(string Target, FileStream Content);

    private GtaKaunasPackage(string modsDir) => _modsDir = modsDir;

    internal IEnumerable<string> Paths => _parts.Select(p => p.Target);

    /// <summary>The latest stable release's translation zip (gta-kaunas-2-v*.zip) with a GitHub SHA-256.</summary>
    internal static async Task<PortwatchAsset> LatestAsync(PortwatchClient client, CancellationToken token)
    {
        var assets = await client.LatestAssetsAsync(Repo, token).ConfigureAwait(false);
        var zips = assets.Where(a => a.Name.StartsWith("gta-kaunas-2-v", StringComparison.OrdinalIgnoreCase) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zips.Count == 1) return zips[0];
        throw new InvalidDataException(zips.Count == 0
            ? "The latest GTA Kaunas 2 release has no gta-kaunas-2-v*.zip file with a SHA-256."
            : "The latest GTA Kaunas 2 release has more than one gta-kaunas-2-v*.zip file.");
    }

    /// <summary>Reads and checks the two runner files from the release zip without touching the runner yet.</summary>
    internal static GtaKaunasPackage Prepare(Stream file, string assetName, string modsDir, CancellationToken token)
    {
        if (!Path.GetExtension(assetName).Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
            assetName != Path.GetFileName(assetName))
            throw new InvalidDataException("The release package is not a zip file.");
        var mods = FullModsDir(modsDir);
        var packs = Path.Combine(Directory.GetParent(mods)!.FullName, "packs");
        var package = new GtaKaunasPackage(mods);
        try
        {
            CheckLinks(mods);
            token.ThrowIfCancellationRequested();
            using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            ZipArchiveEntry? hook = null, pack = null;
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                bool isHook = name.Equals(HookEntry, StringComparison.OrdinalIgnoreCase);
                bool isPack = name.Equals(PackEntry, StringComparison.OrdinalIgnoreCase);
                if (isHook && hook != null || isPack && pack != null)
                    throw new InvalidDataException("Duplicate " + name + " in the release.");
                if (entry.Length < 0 || entry.Length > MaxExpanded - total)
                    throw new InvalidDataException("The release is too large.");
                total += entry.Length;
                if (isHook) hook = entry;
                if (isPack) pack = entry;
            }
            if (hook == null || pack == null)
                throw new InvalidDataException("The release does not contain mods/lt_hook.dll and packs/lt_ui.bin.");
            var buffer = new byte[81920];
            package.Add(Path.Combine(mods, HookName), hook, buffer, token);
            package.Add(Path.Combine(packs, PackName), pack, buffer, token);
            ModPackage.CheckDll(package._parts[0].Content, requireX64: true);
            CheckPack(package._parts[1].Content);
            foreach (var part in package._parts) part.Content.Position = 0;
            return package;
        }
        catch
        {
            package.Dispose();
            throw;
        }
    }

    /// <summary>Adds only files that differ from the release. Existing copies of the mod's own two files are replaced.</summary>
    internal GtaKaunasInstallResult Install(Func<string?> currentModsDir, CancellationToken token)
    {
        if (!string.Equals(currentModsDir(), _modsDir, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The runner changed or is busy. Check the selection and try again.");
        int changed = 0, unchanged = 0;
        var staged = new List<(string Temp, string Target)>();
        try
        {
            foreach (var part in _parts)
            {
                token.ThrowIfCancellationRequested();
                CheckLinks(part.Target);
                if (File.Exists(part.Target) && SameContent(part.Target, part.Content))
                {
                    unchanged++;
                    continue;
                }
                var dir = Path.GetDirectoryName(part.Target)!;
                Directory.CreateDirectory(dir);
                var temp = Path.Combine(dir, Path.GetRandomFileName() + ".tmp");
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    part.Content.Position = 0;
                    part.Content.CopyTo(output);
                }
                staged.Add((temp, part.Target));
            }
            token.ThrowIfCancellationRequested();
            if (!string.Equals(currentModsDir(), _modsDir, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The runner changed or is busy. Check the selection and try again.");
            foreach (var (temp, target) in staged)
            {
                CheckLinks(target);
                File.Move(temp, target, overwrite: true);
                changed++;
            }
            return new GtaKaunasInstallResult(changed, unchanged);
        }
        finally
        {
            foreach (var (temp, _) in staged)
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        foreach (var part in _parts) part.Content.Dispose();
        _parts.Clear();
    }

    private void Add(string target, ZipArchiveEntry entry, byte[] buffer, CancellationToken token)
    {
        int type = (entry.ExternalAttributes >> 16) & 0xf000;
        if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || type is not (0 or 0x8000))
            throw new InvalidDataException("The release contains a link or a special file.");
        token.ThrowIfCancellationRequested();
        var content = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try
        {
            using (var input = entry.Open())
                VerifiedZip.CopyChecked(entry, input, content, buffer);
            _parts.Add(new Part(target, content));
        }
        catch
        {
            content.Dispose();
            throw;
        }
    }

    private static string FullModsDir(string modsDir)
    {
        if (!Path.IsPathFullyQualified(modsDir) || modsDir.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Select a local runner folder.");
        var full = Path.GetFullPath(modsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Path.GetFileName(full).Equals("mods", StringComparison.OrdinalIgnoreCase))
            throw new IOException("This runner has no dedicated mods folder.");
        return full;
    }

    private static bool SameContent(string path, FileStream content)
    {
        try
        {
            using var existing = File.OpenRead(path);
            if (existing.Length != content.Length) return false;
            content.Position = 0;
            var oldHash = SHA256.HashData(existing);
            var newHash = SHA256.HashData(content);
            content.Position = 0;
            return oldHash.AsSpan().SequenceEqual(newHash);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void CheckPack(Stream pack)
    {
        if (pack.Length < 16) throw new InvalidDataException("The release's lt_ui.bin is not a valid LAR1 pack.");
        Span<byte> header = stackalloc byte[16];
        pack.Position = 0;
        pack.ReadExactly(header);
        pack.Position = 0;
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(header[8..12]);
        if (!header[..4].SequenceEqual("LAR1"u8) || version != 1 || 16L + (long)count * 12 > pack.Length)
            throw new InvalidDataException("The release's lt_ui.bin is not a valid LAR1 pack.");
    }

    private static void CheckLinks(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Select a local runner folder.");
        FileSystemInfo? part = new FileInfo(path);
        while (part != null)
        {
            if (part.LinkTarget != null || (part.Exists && (part.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Cannot change a linked file or folder: " + part.FullName);
            part = part is DirectoryInfo dir ? dir.Parent : ((FileInfo)part).Directory;
        }
    }
}

internal sealed record GtaKaunasInstallResult(int Changed, int Unchanged);
