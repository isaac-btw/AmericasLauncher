// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace AmericasLauncher;

/// <summary>
/// ReVIctory page > Quick settings: the most used choices of ReVIctory's own settings window (console, ray tracing,
/// frame cap, FSR, CPU threads, fast/streaming presets). They are read from and written to the same files that window
/// keeps in %LOCALAPPDATA%\revictory: launcher.txt (its own choices) and overlay.txt (shared with the in-game menu:
/// FSR and frame cap). Only the keys shown here are changed; every other line of both files is kept as it is. A key
/// missing from a file shows ReVIctory's own default.
/// </summary>
public partial class MainWindow
{
    private bool _reviQuickLoading;

    private static string ReviLauncherFile => Path.Combine(ReVIctoryLocalFolder, "launcher.txt");
    private static string ReviOverlayFile => Path.Combine(ReVIctoryLocalFolder, "overlay.txt");

    /// <summary><c>key=value</c> lines, as ReVIctory reads them (the last of a key wins).</summary>
    private static Dictionary<string, string> ReviLines(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path)) return map;
        foreach (var line in File.ReadAllLines(path))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return map;
    }

    /// <summary>Sets the given keys in a <c>key=value</c> file and keeps all its other lines.</summary>
    private static void ReviSetLines(string path, IReadOnlyDictionary<string, string> values)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        lines.RemoveAll(l =>
        {
            var eq = l.IndexOf('=');
            return eq > 0 && values.ContainsKey(l[..eq].Trim());
        });
        lines.AddRange(values.Select(kv => $"{kv.Key}={kv.Value}"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }

    private static void ReviSelect(ComboBox box, string? tag, string fallback)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag)
                   ?? box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == fallback);
        box.SelectedItem = item;
    }

    private static string ReviTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    /// <summary>Shows what the files hold, with ReVIctory's defaults for what they do not.</summary>
    private void LoadReVIctoryQuick()
    {
        if (ReviConsoleBox == null) return;
        _reviQuickLoading = true;
        try
        {
            var own = ReviLines(ReviLauncherFile);
            var menu = ReviLines(ReviOverlayFile);
            bool On(string key, bool unset) => own.TryGetValue(key, out var v) ? v == "1" : unset;

            ReviSelect(ReviConsoleBox, On("series_s", false) ? "1" : "0", "0");
            ReviSelect(ReviRtBox, On("ray_tracing", false) ? "1" : "0", "0");
            // The cap is a number of milliseconds; one that is not in the list shows as the nearest preset.
            var cap = menu.TryGetValue("frame_interval_ms", out var c) && double.TryParse(c, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var ms) ? ms : 33.333;
            var nearest = ReviCapBox.Items.OfType<ComboBoxItem>()
                .OrderBy(i => Math.Abs(double.Parse((string)i.Tag, System.Globalization.CultureInfo.InvariantCulture) - cap)).First();
            ReviCapBox.SelectedItem = nearest;
            ReviSelect(ReviFsrBox, menu.GetValueOrDefault("fsr_profile"), "off");
            ReviSelect(ReviThreadsBox, own.GetValueOrDefault("threads"), "auto");
            ReviFastCheck.IsChecked = On("fast", true);
            ReviStreamCheck.IsChecked = On("stream", true);
            ReviSkipIntroCheck.IsChecked = On("skip_intro", false);
            ReviBorderlessCheck.IsChecked = On("borderless", false);
            ReviQuickNote.Text = File.Exists(ReviLauncherFile) ? "" : "ReVIctory's defaults (no settings saved yet).";
        }
        catch (Exception ex)
        {
            ReviQuickNote.Text = "Could not read ReVIctory's settings: " + ex.Message;
        }
        finally
        {
            _reviQuickLoading = false;
        }
        ReVIctoryQuickPanel.IsEnabled = ReVIctoryQuickChecks.IsEnabled = !_reviRunning;
    }

    private void ReviQuick_Changed(object sender, RoutedEventArgs e)
    {
        if (_reviQuickLoading || ReviConsoleBox == null || ReviConsoleBox.SelectedItem == null) return;
        if (_reviRunning)
        {
            // ReVIctory writes its window's choices back when it closes, so a change now would be lost.
            ReviQuickNote.Text = "Close the game first: ReVIctory saves its own settings when it closes.";
            LoadReVIctoryQuick();
            return;
        }
        string Bit(bool? b) => b == true ? "1" : "0";
        try
        {
            ReviSetLines(ReviLauncherFile, new Dictionary<string, string>
            {
                ["series_s"] = ReviTag(ReviConsoleBox),
                ["ray_tracing"] = ReviTag(ReviRtBox),
                ["threads"] = ReviTag(ReviThreadsBox),
                ["fast"] = Bit(ReviFastCheck.IsChecked),
                ["stream"] = Bit(ReviStreamCheck.IsChecked),
                ["skip_intro"] = Bit(ReviSkipIntroCheck.IsChecked),
                ["borderless"] = Bit(ReviBorderlessCheck.IsChecked),
            });
            ReviSetLines(ReviOverlayFile, new Dictionary<string, string>
            {
                ["fsr_profile"] = ReviTag(ReviFsrBox),
                ["frame_interval_ms"] = ReviTag(ReviCapBox),
            });
            ReviQuickNote.Text = "Saved.";
        }
        catch (Exception ex)
        {
            ReviQuickNote.Text = "Could not save: " + ex.Message;
        }
    }
}
