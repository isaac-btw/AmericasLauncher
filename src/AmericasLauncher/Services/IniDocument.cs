// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;

namespace AmericasLauncher.Services;

/// <summary>
/// Section-aware, case-insensitive, comment- and formatting-preserving INI document.
/// Supports both sectionless keys (section = "") and [section] blocks.
/// </summary>
public sealed class IniDocument
{
    private readonly List<string> _lines;
    private readonly string _newline;

    private IniDocument(List<string> lines, string newline)
    {
        _lines = lines;
        _newline = newline;
    }

    public static IniDocument Parse(string? text)
    {
        var raw = text ?? string.Empty;
        var newline = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Length == 0
            ? new List<string>()
            : normalized.Split('\n').ToList();

        // Trim a single trailing empty line caused by trailing newline so appended lines stay neat;
        // preserve whether original text ended with a newline via ToString().
        if (lines.Count > 0 && lines[^1].Length == 0 && (normalized.EndsWith('\n') || lines.Count == 1))
        {
            if (lines.Count > 1 || normalized == "\n")
                lines.RemoveAt(lines.Count - 1);
            else if (normalized.Length == 0)
                lines.Clear();
        }

        return new IniDocument(lines, newline);
    }

    public static IniDocument Load(string path)
    {
        if (!File.Exists(path)) return new IniDocument(new List<string>(), "\n");
        return Parse(File.ReadAllText(path));
    }

    public string? Get(string? section, string key)
    {
        var targetSection = (section ?? string.Empty).Trim();
        var currentSection = string.Empty;
        string? result = null;

        foreach (var raw in _lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#') continue;

            if (TryParseSection(trimmed, out var secName))
            {
                currentSection = secName;
                continue;
            }

            if (!string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                continue;

            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;

            var k = trimmed[..eq].Trim();
            if (!string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) continue;

            result = StripInlineComment(trimmed[(eq + 1)..]).Trim();
        }

        return result;
    }

    /// <summary>
    /// Reads all key/value pairs in <paramref name="section"/> (or across all sections if <paramref name="section"/> is null).
    /// </summary>
    public Dictionary<string, string> GetSectionValues(string? section = null)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var currentSection = string.Empty;

        foreach (var raw in _lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#') continue;

            if (TryParseSection(trimmed, out var secName))
            {
                currentSection = secName;
                continue;
            }

            if (section != null && !string.Equals(currentSection, section.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;

            var k = trimmed[..eq].Trim();
            var v = StripInlineComment(trimmed[(eq + 1)..]).Trim();
            values[k] = v;
        }

        return values;
    }

    public void Set(string? section, string key, string value, string separator = " = ")
    {
        var targetSection = (section ?? string.Empty).Trim();
        var currentSection = string.Empty;
        var sectionHeaderIndex = -1;
        var sectionEndIndex = -1;
        var lastMatchIndex = -1;

        for (var i = 0; i < _lines.Count; i++)
        {
            var trimmed = _lines[i].Trim();
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#') continue;

            if (TryParseSection(trimmed, out var secName))
            {
                if (sectionHeaderIndex >= 0 && sectionEndIndex < 0 &&
                    string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                {
                    sectionEndIndex = i;
                }

                currentSection = secName;
                if (sectionHeaderIndex < 0 &&
                    string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                {
                    sectionHeaderIndex = i;
                }
                continue;
            }

            if (!string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                continue;

            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;

            var k = trimmed[..eq].Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                lastMatchIndex = i;
        }

        var entryLine = key + separator + value;

        if (lastMatchIndex >= 0)
        {
            var existing = _lines[lastMatchIndex];
            var comment = ExtractTrailingComment(existing);
            _lines[lastMatchIndex] = comment.Length > 0 ? $"{entryLine} {comment}" : entryLine;
            return;
        }

        if (string.IsNullOrEmpty(targetSection))
        {
            var insertAt = _lines.FindIndex(l => TryParseSection(l.Trim(), out _));
            if (insertAt < 0) insertAt = _lines.Count;
            while (insertAt > 0 && _lines[insertAt - 1].Trim().Length == 0) insertAt--;
            _lines.Insert(insertAt, entryLine);
            return;
        }

        if (sectionHeaderIndex >= 0)
        {
            var insertAt = sectionEndIndex >= 0 ? sectionEndIndex : _lines.Count;
            while (insertAt > sectionHeaderIndex + 1 && _lines[insertAt - 1].Trim().Length == 0)
                insertAt--;
            _lines.Insert(insertAt, entryLine);
            return;
        }

        if (_lines.Count > 0 && _lines[^1].Trim().Length > 0)
            _lines.Add(string.Empty);
        _lines.Add($"[{targetSection}]");
        _lines.Add(entryLine);
    }

    public bool Remove(string? section, string key)
    {
        var targetSection = (section ?? string.Empty).Trim();
        var currentSection = string.Empty;
        var removed = false;

        var toRemove = new List<int>();
        for (var i = 0; i < _lines.Count; i++)
        {
            var trimmed = _lines[i].Trim();
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#') continue;

            if (TryParseSection(trimmed, out var secName))
            {
                currentSection = secName;
                continue;
            }

            if (!string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                continue;

            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;

            if (string.Equals(trimmed[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase))
                toRemove.Add(i);
        }

        for (var i = toRemove.Count - 1; i >= 0; i--)
        {
            _lines.RemoveAt(toRemove[i]);
            removed = true;
        }

        return removed;
    }

    public override string ToString() =>
        _lines.Count == 0 ? string.Empty : string.Join(_newline, _lines) + _newline;

    public void SaveAtomic(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best effort */ }
            throw;
        }
    }

    private static bool TryParseSection(string trimmedLine, out string sectionName)
    {
        if (trimmedLine.Length >= 2 && trimmedLine[0] == '[')
        {
            var close = trimmedLine.IndexOf(']');
            if (close > 0)
            {
                sectionName = trimmedLine[1..close].Trim();
                return true;
            }
        }
        sectionName = string.Empty;
        return false;
    }

    private static string StripInlineComment(string value)
    {
        var idx = value.IndexOfAny([';', '#']);
        return idx >= 0 ? value[..idx] : value;
    }

    private static string ExtractTrailingComment(string line)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return string.Empty;
        var rhs = line[(eq + 1)..];
        var idx = rhs.IndexOfAny([';', '#']);
        return idx >= 0 ? rhs[idx..].TrimEnd() : string.Empty;
    }
}
