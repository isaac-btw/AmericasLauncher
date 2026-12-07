// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>Shared URL validation and safe archive extraction helpers.</summary>
internal static partial class SecurityChecks
{
    internal const long DefaultMaxExtractBytes = 4L * 1024 * 1024 * 1024; // 4 GiB
    internal const int DefaultMaxEntries = 50_000;

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepoSlugRegex();

    /// <summary>True when <paramref name="url"/> is an absolute http:// or https:// URL with a host.</summary>
    internal static bool IsSafeBrowserUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        return (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrEmpty(uri.Host);
    }

    /// <summary>True when <paramref name="url"/> is an HTTPS URL on github.com or *.githubusercontent.com (default port).</summary>
    internal static bool IsTrustedGitHubDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort)
            return false;
        return string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <paramref name="url"/> is a safe HTTPS Git repository URL (blocks leading '-' option injection,
    /// embedded userinfo, quotes, whitespace, control characters, and non-HTTPS schemes).
    /// </summary>
    internal static bool IsSafeGitUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('-')) return false;
        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch == '"') return false;
        }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(uri.Host)
            && string.IsNullOrEmpty(uri.UserInfo);
    }

    /// <summary>True when <paramref name="slug"/> is a clean "owner/repo" GitHub repository slug.</summary>
    internal static bool IsValidGitHubRepoSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || !RepoSlugRegex().IsMatch(slug)) return false;
        var slash = slug.IndexOf('/');
        var owner = slug[..slash];
        var repo = slug[(slash + 1)..];
        return owner is not ("." or "..") && repo is not ("." or "..");
    }

    /// <summary>
    /// Extracts a zip archive into <paramref name="destinationDir"/> while rejecting Zip Slip path traversal,
    /// rooted entries, and excessive entry counts or decompressed byte totals (zip bombs).
    /// </summary>
    internal static void SafeExtractZip(
        string zipPath,
        string destinationDir,
        bool overwrite = true,
        long maxTotalBytes = DefaultMaxExtractBytes,
        int maxEntries = DefaultMaxEntries)
    {
        Directory.CreateDirectory(destinationDir);
        var root = Path.GetFullPath(destinationDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > maxEntries)
            throw new InvalidDataException("Zip archive contains too many entries.");

        var buffer = new byte[81920];
        long totalBytes = 0;

        foreach (var entry in zip.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.StartsWith('/') || Path.IsPathRooted(normalized))
                throw new InvalidDataException("Unsafe path in zip: " + entry.FullName);

            var target = Path.GetFullPath(Path.Combine(destinationDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe path in zip: " + entry.FullName);

            if (normalized.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var overflowed = false;
            using (var input = entry.Open())
            using (var output = new FileStream(target, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > maxTotalBytes)
                    {
                        overflowed = true;
                        break;
                    }
                    output.Write(buffer, 0, read);
                }
            }

            if (overflowed)
            {
                try { File.Delete(target); } catch (IOException) { }
                throw new InvalidDataException("Zip archive exceeds the maximum allowed extracted size.");
            }
        }
    }
}
