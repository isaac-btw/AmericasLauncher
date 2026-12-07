// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;

namespace AmericasLauncher.Services;

/// <summary>Shared URL validation and safe archive extraction helpers.</summary>
internal static class SecurityChecks
{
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
    /// Extracts a zip archive into <paramref name="destinationDir"/> while rejecting Zip Slip path traversal
    /// and rooted entries.
    /// </summary>
    internal static void SafeExtractZip(string zipPath, string destinationDir, bool overwrite = true)
    {
        Directory.CreateDirectory(destinationDir);
        var root = Path.GetFullPath(destinationDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using var zip = ZipFile.OpenRead(zipPath);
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
            entry.ExtractToFile(target, overwrite);
        }
    }
}
