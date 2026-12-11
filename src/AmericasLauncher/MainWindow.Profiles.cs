// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private void UpdateLaunchProfileButtonState()
    {
        if (LaunchProfileButton == null) return;
        // Darner, FoxHound and ReVIctory are started by their own pages, which do not read launch profiles.
        LaunchProfileButton.Visibility = _config.EnableLaunchProfileSync && Selected is { IsPageRunner: false }
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EditLaunchProfile_Click(object sender, RoutedEventArgs e)
    {
        if (!_config.EnableLaunchProfileSync || Selected is not { } profile) return;

        var existing = _config.RunnerProfiles.TryGetValue(profile.Id, out var saved)
            ? saved
            : new RunnerLaunchProfile();

        var comboStyle = TryFindResource("ModernComboBox") as Style;
        ComboBox MakeCombo(params (string Tag, string Text)[] items)
        {
            var c = new ComboBox { Width = 360, Margin = new Thickness(0, 0, 0, 10) };
            if (comboStyle != null) c.Style = comboStyle;
            foreach (var (tag, text) in items)
                c.Items.Add(new ComboBoxItem { Tag = tag, Content = Localizer.T(text) });
            return c;
        }

        var consoleBox = MakeCombo(
            ("default", "Default"),
            ("series-x", "Xbox Series X"),
            ("series-s", "Xbox Series S"),
            ("off", "Off"));
        NvSelectTag(consoleBox, existing.ConsoleTarget, "default");

        var streamBox = MakeCombo(
            ("", "Default (runner decides)"),
            ("2048", "2048 MB"),
            ("4096", "4096 MB"),
            ("6144", "6144 MB"),
            ("8192", "8192 MB"),
            ("12288", "12288 MB"));
        NvSelectTag(streamBox, existing.StreamBudgetMb?.ToString() ?? "", "");

        var waveBox = MakeCombo(
            ("", "Default"),
            ("32", "32 lanes"),
            ("64", "64 lanes"));
        NvSelectTag(waveBox, existing.WaveLanes, "");

        var rtBox = MakeCombo(
            ("default", "Default (keep existing)"),
            ("off", "Off"),
            ("hardware", "Hardware RT"),
            ("software", "Software RT"));
        NvSelectTag(rtBox, existing.RayTracing, "default");

        var syncCheck = new CheckBox
        {
            Content = Localizer.T("Sync overrides into options.ini / settings.ini before launch"),
            IsChecked = existing.SyncIniBeforeLaunch,
            Foreground = Themed("Text.Heading"),
            Margin = new Thickness(0, 4, 0, 0)
        };

        var win = NewDialog($"{profile.Name} — {Localizer.T("Launch Profile")}", 460, 430);
        var save = new Button { Content = Localizer.T("Save"), Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(20, 8, 20, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Localizer.T("Cancel"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };

        save.Click += (_, _) =>
        {
            var budgetRaw = NvSelectedTag(streamBox);
            var updated = new RunnerLaunchProfile
            {
                ConsoleTarget = NvSelectedTag(consoleBox),
                StreamBudgetMb = int.TryParse(budgetRaw, out var mb) ? mb : null,
                WaveLanes = NvSelectedTag(waveBox),
                RayTracing = NvSelectedTag(rtBox),
                SyncIniBeforeLaunch = syncCheck.IsChecked == true
            };
            _config.RunnerProfiles[profile.Id] = updated;

            _configService.Save(_config);
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();

        win.Content = DialogLayout(new UIElement[]
        {
            Txt(Localizer.T("Console target:")), consoleBox,
            Txt(Localizer.T("Stream budget (stream_budget):")), streamBox,
            Txt(Localizer.T("Wave lanes (wave_lanes):")), waveBox,
            Txt(Localizer.T("Pre-launch Ray Tracing:")), rtBox,
            syncCheck
        }, save, cancel);
        win.ShowDialog();
    }
}
