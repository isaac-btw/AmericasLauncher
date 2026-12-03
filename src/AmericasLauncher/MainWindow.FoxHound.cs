// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Services;
using System.Windows.Controls;

namespace AmericasLauncher;

// FoxHound (github.com/readmet3xt-lab/foxhound): a standalone program. The launcher only downloads, unpacks and starts
// it; its settings stay in its own window and its own files (%LOCALAPPDATA%\foxhound, %LOCALAPPDATA%\victory).
public partial class MainWindow
{
    private const string FoxHoundRepo = "readmet3xt-lab/foxhound";

    private bool _foxBusy;
    private string? _foxNote;   // the last result or problem, shown instead of the default status line

    private static string FoxHoundRoot => Path.Combine(Paths.Root, "foxhound");
    private string FoxHoundExe => ReleaseExecutable(RunnerDistribution.Foxhound, FoxHoundRoot, "Foxhound.exe");
    private bool FoxHoundInstalled => File.Exists(FoxHoundExe);

    private void UpdateFoxHoundState()
    {
        if (FoxHoundStatusText == null) return;
        if (!_foxBusy)
        {
            if (_foxNote != null) FoxHoundStatusText.Text = _foxNote;
            else FoxHoundStatusText.Text = FoxHoundInstalled
                ? $"Installed in {FoxHoundRoot}" + (string.IsNullOrEmpty(_config.FoxHoundTag) ? "" : $" (release {_config.FoxHoundTag})")
                : "Not installed yet. Click Install.";
        }
        FoxHoundInstallButton.IsEnabled = !_foxBusy;
        FoxHoundCheckButton.IsEnabled = !_foxBusy && FoxHoundInstalled;
        FoxHoundOpenButton.IsEnabled = !_foxBusy && FoxHoundInstalled;
    }

    private async void FoxHoundInstall_Click(object sender, RoutedEventArgs e) =>
        await ShowRunnerReleasesAsync(RunnerDistribution.Foxhound);

    private async void FoxHoundCheck_Click(object sender, RoutedEventArgs e) =>
        await ShowRunnerReleasesAsync(RunnerDistribution.Foxhound);

    private void FoxHoundOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!FoxHoundInstalled) return;
        try
        {
            Process.Start(new ProcessStartInfo(FoxHoundExe) { WorkingDirectory = FoxHoundRoot, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _foxNote = "Could not start Foxhound.exe: " + ex.Message;
            UpdateFoxHoundState();
        }
    }

    private void FoxHoundReleases_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo($"https://github.com/{FoxHoundRepo}/releases") { UseShellExecute = true });
}

// ---- FoxHound settings: %LOCALAPPDATA%\foxhound\launcher.ini (the file its own window writes) ----
public partial class MainWindow
{
    private static string FoxIniPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "foxhound", "launcher.ini");

    // Values in this file are paths with doubled backslashes (C:\\Game6\\...).
    private static readonly string[] FoxPathKeys = { "game_exe", "streamline_dir" };

    private static string? FoxGet(IReadOnlyList<string> lines, string key)
    {
        string? value = null;
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0 || line[..eq].Trim() != key) continue;
            value = line[(eq + 1)..];   // the last line of a key wins
        }
        if (value == null) return null;
        return FoxPathKeys.Contains(key) ? value.Replace("\\\\", "\\") : value;
    }

    private static void FoxSet(List<string> lines, string key, string value)
    {
        var stored = FoxPathKeys.Contains(key) ? value.Replace("\\", "\\\\") : value;
        var found = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var eq = lines[i].IndexOf('=');
            if (eq <= 0 || lines[i][..eq].Trim() != key) continue;
            lines[i] = key + "=" + stored;
            found = true;
        }
        if (!found) lines.Add(key + "=" + stored);
    }

    private static void FillFoxCombo(ComboBox box, params (string Tag, string Label)[] items)
    {
        if (box.Items.Count > 0) return;
        foreach (var (tag, label) in items)
            box.Items.Add(new ComboBoxItem { Tag = tag, Content = label });
    }

    /// <summary>Shows the values of launcher.ini (defaults for the keys it does not have yet).</summary>
    private void LoadFoxSettings()
    {
        if (FoxResBox == null) return;
        FillFoxCombo(FoxResBox, ("1080", "1080p class: Series S (lightest)"), ("1440", "1440p: Series X (tested)"), ("4k", "4K: Series X profile"));
        FillFoxCombo(FoxDlssBox, ("off", "Off"), ("dlaa", "DLAA"), ("quality", "Quality"), ("balanced", "Balanced"), ("performance", "Performance"));
        FillFoxCombo(FoxFramegenBox, ("off", "Off"), ("dlss", "DLSS"), ("fsr", "FSR"));
        FillFoxCombo(FoxDisplayBox, ("fullscreen", "Fullscreen (borderless)"), ("borderless", "Borderless window"), ("window", "Window with a title bar"));
        FillFoxCombo(FoxFpsBox, ("title", "30 fps (the title's own)"), ("60", "60 fps (experimental)"));
        FillFoxCombo(FoxTexBox, ("auto", "Auto"), ("ondemand", "Detail on demand"), ("all", "All detail loaded"));
        FillFoxCombo(FoxPriorityBox, ("normal", "Normal"), ("above", "Above normal"), ("high", "High"));
        FillFoxCombo(FoxProfileBox, ("1", "Profile 1"), ("2", "Profile 2"), ("3", "Profile 3"), ("4", "Profile 4"));

        var exists = File.Exists(FoxIniPath);
        FoxSaveButton.IsEnabled = exists;
        FoxSettingsInfo.Text = exists
            ? Localizer.T($"Saved in {FoxIniPath}. FoxHound reads them when it starts. Keys this page does not show are kept as they are.")
            : Localizer.T("No FoxHound settings yet. Run Foxhound.exe once and choose its game folder; then these settings appear here.");

        var lines = exists ? File.ReadAllLines(FoxIniPath).ToList() : new List<string>();
        FoxGameExeBox.Text = FoxGet(lines, "game_exe") ?? "";
        FoxStreamlineBox.Text = FoxGet(lines, "streamline_dir") ?? "";
        FoxSelect(FoxResBox, FoxGet(lines, "resolution"), "1440");
        FoxSelect(FoxDlssBox, FoxGet(lines, "dlss"), "quality");
        FoxSelect(FoxFramegenBox, FoxGet(lines, "framegen"), "off");
        FoxSelect(FoxDisplayBox, FoxGet(lines, "display"), "fullscreen");
        FoxSelect(FoxFpsBox, FoxGet(lines, "fps"), "title");
        FoxSelect(FoxTexBox, FoxGet(lines, "textures"), "auto");
        FoxSelect(FoxPriorityBox, FoxGet(lines, "priority"), "normal");
        FoxSelect(FoxProfileBox, FoxGet(lines, "profile"), "1");
        FoxVramBox.Text = FoxGet(lines, "vram") ?? "auto";
        FoxAmbientBox.Text = FoxGet(lines, "ambient") ?? "0.8";
        FoxWaterBox.Text = FoxGet(lines, "water") ?? "";
        FoxLogBox.Text = FoxGet(lines, "log") ?? "warn";
        FoxSettingsStatus.Text = "";
    }

    private static void FoxSelect(ComboBox box, string? value, string fallback) =>
        NvSelectTag(box, value ?? fallback, fallback);

    private void FoxSave_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(FoxIniPath))
        {
            FoxSettingsStatus.Text = "Run Foxhound.exe once first: the settings file is created then.";
            return;
        }
        try
        {
            var lines = File.ReadAllLines(FoxIniPath).ToList();
            FoxSet(lines, "game_exe", FoxGameExeBox.Text.Trim());
            FoxSet(lines, "streamline_dir", FoxStreamlineBox.Text.Trim());
            FoxSet(lines, "resolution", NvSelectedTag(FoxResBox));
            FoxSet(lines, "dlss", NvSelectedTag(FoxDlssBox));
            FoxSet(lines, "framegen", NvSelectedTag(FoxFramegenBox));
            FoxSet(lines, "display", NvSelectedTag(FoxDisplayBox));
            FoxSet(lines, "fps", NvSelectedTag(FoxFpsBox));
            FoxSet(lines, "textures", NvSelectedTag(FoxTexBox));
            FoxSet(lines, "priority", NvSelectedTag(FoxPriorityBox));
            FoxSet(lines, "profile", NvSelectedTag(FoxProfileBox));
            FoxSet(lines, "vram", FoxVramBox.Text.Trim());
            FoxSet(lines, "ambient", FoxAmbientBox.Text.Trim());
            FoxSet(lines, "log", FoxLogBox.Text.Trim());
            if (FoxWaterBox.Text.Trim().Length > 0) FoxSet(lines, "water", FoxWaterBox.Text.Trim());
            File.WriteAllText(FoxIniPath, string.Join("\r\n", lines) + "\r\n", new System.Text.UTF8Encoding(false));
            FoxSettingsStatus.Text = Localizer.T("Saved. FoxHound uses them the next time it starts.");
        }
        catch (Exception ex)
        {
            FoxSettingsStatus.Text = Localizer.T("Could not save: ") + ex.Message;
        }
    }

    private void FoxBrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = Localizer.T("Game exe (game_scarlett_master.exe)"), Filter = "Game executable (*.exe)|*.exe" };
        if (dlg.ShowDialog(this) == true) FoxGameExeBox.Text = dlg.FileName;
    }

    private void FoxBrowseStreamline_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("Streamline folder (bin\\x64)") };
        if (dlg.ShowDialog(this) == true) FoxStreamlineBox.Text = dlg.FolderName;
    }
}
