// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

public sealed class RunnerArtifactValidator(HttpClient http)
{
    private const long MaximumBytes = 2L * 1024 * 1024 * 1024;

    public async Task<string> PrepareAsync(RunnerDistribution distribution, ReleaseArtifact artifact, string staging,
        CancellationToken ct = default)
    {
        if (!distribution.AssetNames.Contains(artifact.Name, StringComparer.OrdinalIgnoreCase) ||
            !Uri.TryCreate(artifact.DownloadUrl, UriKind.Absolute, out var downloadUri) || downloadUri.Scheme != "https")
            throw new InvalidDataException("Invalid runner asset.");
        Directory.CreateDirectory(staging);
        var archive = Path.Combine(staging, "download");
        using (var response = await http.GetAsync(artifact.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, ct)) != 0)
            {
                total += count;
                if (total > MaximumBytes || (artifact.Size is > 0 && total > artifact.Size))
                    throw new InvalidDataException("Download exceeds the expected size.");
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
            }
            if (total == 0 || (artifact.Size != null && total != artifact.Size) ||
                (response.Content.Headers.ContentLength is { } length && total != length))
                throw new InvalidDataException("Empty or incomplete download.");
        }
        string hash;
        await using (var input = File.OpenRead(archive)) hash = Convert.ToHexString(await SHA256.HashDataAsync(input, ct));
        if (artifact.Digest != null)
        {
            if (!artifact.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                artifact.Digest.Length != 71 || !artifact.Digest[7..].All(Uri.IsHexDigit))
                throw new InvalidDataException("Unsupported or malformed authoritative digest.");
            if (!string.Equals(hash, artifact.Digest[7..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 does not match the upstream asset digest.");
        }
        var payload = Path.Combine(staging, "payload");
        Directory.CreateDirectory(payload);
        if (distribution.Zip) Extract(archive, payload, distribution);
        else File.Copy(archive, Path.Combine(payload, artifact.Name));
        var required = distribution.Zip ? distribution.RequiredFiles : new[] { artifact.Name };
        foreach (var name in required) VerifyExecutable(Path.Combine(payload, name));
        return hash;
    }

    private static void Extract(string archive, string payload, RunnerDistribution distribution)
    {
        using var zip = ZipFile.OpenRead(archive);
        var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
        if (entries.Count == 0 || entries.Count > 1000) throw new InvalidDataException("Invalid archive contents.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? prefix = null;
        long expanded = 0;
        foreach (var entry in entries)
        {
            // A flat archive or exactly one wrapper directory. No paths, links, ADS, duplicate names or data files.
            var parts = entry.FullName.Replace('\\', '/').Split('/');
            if (parts.Length > 2 || parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("Unsafe archive path or symbolic link.");
            var folder = parts.Length == 2 ? parts[0] : "";
            prefix ??= folder;
            var name = parts[^1];
            if (folder != prefix || !names.Add(name) || !distribution.ManagedFiles.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected archive layout or file. The runner's package layout needs review.");
            expanded = checked(expanded + entry.Length);
            if (expanded > MaximumBytes) throw new InvalidDataException("Archive is too large.");
            entry.ExtractToFile(Path.Combine(payload, name));
        }
    }

    public static void VerifyExecutable(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (stream.Length < 64 || reader.ReadUInt16() != 0x5A4D) throw new InvalidDataException("Missing or invalid Windows executable.");
        stream.Position = 0x3c;
        var offset = reader.ReadInt32();
        if (offset < 64 || offset > stream.Length - 24) throw new InvalidDataException("Invalid PE header.");
        stream.Position = offset;
        if (reader.ReadUInt32() != 0x00004550) throw new InvalidDataException("Invalid PE signature.");
    }
}
