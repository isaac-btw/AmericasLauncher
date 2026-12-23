// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.Json;

namespace AmericasLauncher.Services;

internal static class VodkaConsolePreset
{
    private static readonly Dictionary<string, string> UpdatedValues = new(StringComparer.Ordinal)
    {
        ["reflection_quality"] = "ultra",
        ["full_reflections"] = "on",
        ["volumetrics_quality"] = "high",
        ["texture_streaming_quality"] = "high",
        ["ped_max_texture_quality"] = "ultra",
        ["ped_prop_max_texture_quality"] = "ultra",
        ["weapon_max_texture_quality"] = "high",
        ["vrs_enabled"] = "off"
    };

    internal static void ApplyNamed(string path, (string Key, string Value)[] legacy, string version, string mode)
    {
        bool updated = version == "0.9.1";
        var marker = path + ".al-ps5-pro-091.json";
        FolderTransfer.CheckPath(marker);

        // Retire a previous generation before applying another. Keep the old
        // record format and Series S/X behavior intact for v0.7.7.
        if (updated) Apply(path, legacy, "x");
        if (!updated || mode != "pro")
        {
            if (VodkaReleaseSwap.Exists(marker)) ApplyUpdated(path, marker, UpdatedPreset(legacy), on: false);
            if (!updated) Apply(path, legacy, mode);
            return;
        }
        ApplyUpdated(path, marker, UpdatedPreset(legacy), on: true);
    }

    private static Dictionary<string, string> UpdatedPreset((string Key, string Value)[] legacy) =>
        legacy.Select(item => new KeyValuePair<string, string>(item.Key, item.Value)).Concat(UpdatedValues)
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal);

    // Remember only changed values per target, with publication before the INI write.
    // Cleanup leaves any later manual edits alone and removes keys that were absent.
    private static void ApplyUpdated(string path, string marker, Dictionary<string, string> preset, bool on)
    {
        Dictionary<string, string?> original;
        try
        {
            original = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(marker))
                ?? throw new IOException("Cannot read the Vodka v0.9.1 PS5 Pro settings record.");
        }
        catch (FileNotFoundException) { original = new(StringComparer.Ordinal); }
        catch (DirectoryNotFoundException) when (!on) { return; }
        catch (JsonException ex) { throw new IOException("Cannot read the Vodka v0.9.1 PS5 Pro settings record.", ex); }
        if (original.Any(item => !preset.ContainsKey(item.Key) || item.Value?.IndexOfAny(['\r', '\n', '\0']) >= 0))
            throw new IOException("Cannot read the Vodka v0.9.1 PS5 Pro settings record.");

        void Confirm()
        {
            FolderTransfer.CheckPath(marker);
            if (!VodkaDefaultSaves.CanWrite(path, directory: false))
                throw new IOException("PS5 Pro requires an existing safe Vodka settings.ini. Start this profile in Series S or Series X first.");
        }

        if (!on && !VodkaReleaseSwap.Exists(path)) { FolderTransfer.CheckPath(path); return; }
        Confirm();
        CnfIni.Update(path, text =>
        {
            var current = CnfIni.Rows(text).GroupBy(row => row.Key).ToDictionary(group => group.Key, group => group.Last().Value);
            var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (on)
            {
                bool publish = false;
                foreach (var (key, applied) in preset)
                {
                    var before = current.GetValueOrDefault(key);
                    if (before == applied) continue;
                    changes.Add(key, applied);
                    if (!original.TryGetValue(key, out var saved) || saved != before)
                    {
                        original[key] = before;
                        publish = true;
                    }
                }
                if (publish)
                {
                    Confirm();
                    var temp = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            JsonSerializer.Serialize(stream, original);
                            stream.Flush(flushToDisk: true);
                        }
                        File.Move(temp, marker, overwrite: true);
                    }
                    finally { File.Delete(temp); }
                }
            }
            else
            {
                foreach (var (key, before) in original)
                    if (current.GetValueOrDefault(key) == preset[key]) changes.Add(key, before);
            }
            return changes.Count == 0 ? text : CnfIni.ReplaceFlatValues(text, changes);
        }, Confirm);
        if (!on)
        {
            FolderTransfer.CheckPath(marker);
            File.Delete(marker);
        }
    }

    // The caller holds the save lease. Vodka can rewrite settings.ini, so keep
    // the list of keys changed by the preset beside it rather than in a comment.
    internal static void Apply(string path, (string Key, string Value)[] preset, string mode, bool legacyReset = false)
    {
        bool on = mode == "pro";
        var marker = path + ".al-ps5-pro";
        FolderTransfer.CheckPath(marker);
        HashSet<string> tracked;
        try { tracked = File.ReadAllLines(marker).ToHashSet(StringComparer.Ordinal); }
        catch (FileNotFoundException) { tracked = new(StringComparer.Ordinal); }
        catch (DirectoryNotFoundException) when (!on && !legacyReset) { return; }
        if (tracked.Any(key => !preset.Any(setting => setting.Key == key)))
            throw new IOException("Cannot read the PS5 Pro settings record.");
        if (!on && tracked.Count == 0 && !legacyReset) return;

        void Confirm()
        {
            FolderTransfer.CheckPath(marker);
            if (!VodkaDefaultSaves.CanWrite(path, directory: false))
                throw new IOException("PS5 Pro requires an existing safe Vodka settings.ini. Start this profile in Series S or Series X first.");
        }

        // S/X can let the runner regenerate a missing file. Keep the record
        // in case the regenerated settings still contain any tracked values.
        if (!on && !legacyReset)
        {
            FolderTransfer.CheckPath(path);
            try { File.GetAttributes(path); }
            catch (FileNotFoundException) { return; }
        }
        Confirm();
        CnfIni.Update(path, text =>
        {
            var values = CnfIni.Rows(text).GroupBy(row => row.Key).ToDictionary(rows => rows.Key, rows => rows.Last().Value);
            var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (key, value) in preset)
            {
                var current = values.GetValueOrDefault(key);
                if (on && current != value) changes.Add(key, value);
                if (!on && current == value && (legacyReset || tracked.Contains(key))) changes.Add(key, "default");
            }
            if (changes.Count == 0) return text;
            if (on && changes.Keys.Any(key => !tracked.Contains(key)))
            {
                // Publish ownership before changing settings, so an interruption
                // cannot leave applied values with no record for later cleanup.
                Confirm();
                tracked.UnionWith(changes.Keys);
                var temp = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        using var writer = new StreamWriter(stream, leaveOpen: true);
                        foreach (var key in tracked) writer.WriteLine(key);
                        writer.Flush();
                        stream.Flush(flushToDisk: true);
                    }
                    File.Move(temp, marker, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            return CnfIni.ReplaceFlatValues(text, changes);
        }, Confirm);
        if (!on)
        {
            FolderTransfer.CheckPath(marker);
            File.Delete(marker);
        }
    }
}
