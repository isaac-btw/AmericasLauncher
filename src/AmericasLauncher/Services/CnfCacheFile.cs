// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>The packaged launch.ps1 clears inherited LARP_* variables and then imports user.env.
/// Keep the runner's own file authoritative. Do not patch scripts or replace other launch options.</summary>
internal sealed class CnfCacheFile
{
    internal const string Cache = "LARP_CACHE_DIR";
    internal const string Pipelines = "LARP_PIPELINE_CACHE_DIR";

    private readonly string _path;
    private readonly byte[]? _original;
    private readonly Encoding _encoding;
    private readonly string _text;

    internal static CnfCacheFile? Open(string folder)
    {
        var script = Path.Combine(folder, "bin", "launch.ps1");
        if (!File.Exists(script)) return null;
        FolderTransfer.CheckPath(script);
        var source = File.ReadAllText(script);
        if (!source.Contains("user.env", StringComparison.OrdinalIgnoreCase)
            || !source.Contains(Cache, StringComparison.OrdinalIgnoreCase)) return null;
        return new CnfCacheFile(Path.Combine(folder, "user.env"));
    }

    private CnfCacheFile(string path)
    {
        _path = path;
        _original = ReadBytes();
        var bytes = _original ?? [];
        // Windows PowerShell reads BOM-less files with the system ANSI code page. Do not guess
        // the encoding of an existing non-ASCII file. A new file needs a BOM for non-ASCII paths.
        _encoding = bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble) ? new UnicodeEncoding(false, true, true)
            : bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble) ? new UnicodeEncoding(true, true, true)
            : new UTF8Encoding(true, true);
        var bom = bytes.AsSpan().StartsWith(_encoding.Preamble);
        if (!bom && bytes.Any(b => b >= 128))
            throw new IOException("Save user.env as UTF-8 with BOM before changing cache folders.");
        _text = _encoding.GetString(bytes.AsSpan(bom ? _encoding.Preamble.Length : 0));
        if (_text.Contains('\0')) throw new IOException("Cannot read the encoding of user.env.");
    }

    private byte[]? ReadBytes()
    {
        FolderTransfer.CheckPath(_path);
        try
        {
            using var file = File.OpenRead(_path);
            if (file.Length > 1024 * 1024) throw new IOException("The user.env file is too large.");
            var data = new byte[file.Length];
            file.ReadExactly(data);
            return data;
        }
        catch (FileNotFoundException) { return null; }
    }

    private Match? Entry(string key)
    {
        if (key is not (Cache or Pipelines)) throw new ArgumentException(nameof(key));
        var matches = Regex.Matches(_text, @"^[ \t]*" + key + @"[ \t]*=[ \t]*([^\r\n]*)(?:\r?\n|$)",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (matches.Count > 1) throw new IOException($"Remove the duplicate {key} entries in user.env first.");
        return matches.Count == 1 ? matches[0] : null;
    }

    internal string Get(string key)
    {
        var value = Entry(key)?.Groups[1].Value.Trim() ?? "";
        if (value is ['"', .., '"'] or ['\'', .., '\'']) value = value[1..^1];
        return value;
    }

    internal void Save(string key, string value)
    {
        if (value.Length != 0 && (!Path.IsPathFullyQualified(value) || value.IndexOfAny(['\r', '\n', '\0', '"']) >= 0))
            throw new IOException("Choose an absolute folder path.");
        var entry = Entry(key);
        var line = value.Length == 0 ? "" : key + "=" + value;
        var newline = _text.Contains("\r\n") || !_text.Contains('\n') ? "\r\n" : "\n";
        string updated;
        if (entry == null)
        {
            if (value.Length == 0) return;
            updated = _text + (_text.Length == 0 || _text.EndsWith('\n') ? "" : newline) + line + newline;
        }
        else
        {
            var ending = entry.Value[entry.Value.TrimEnd('\r', '\n').Length..];
            updated = _text.Remove(entry.Index, entry.Length).Insert(entry.Index, line.Length == 0 ? "" : line + ending);
        }

        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var encoding = _original != null && !_original.AsSpan().StartsWith(_encoding.Preamble)
                && updated.All(c => c < 128) ? new UTF8Encoding(false) : _encoding;
            File.WriteAllText(temp, updated, encoding);
            var current = ReadBytes();
            if (_original == null) File.Move(temp, _path);
            else if (current == null || !_original.AsSpan().SequenceEqual(current))
                throw new IOException("user.env changed. Refresh Folders and try again.");
            else File.Replace(temp, _path, null);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
