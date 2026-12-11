// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Manages unlimited user-defined runners persisted in %LOCALAPPDATA%\AmericasLauncher\custom-runners.json
/// via <see cref="RunnerRegistryService"/> (separate from the legacy 3 fixed slots).
/// </summary>
public partial class MainWindow
{
    private void RefreshUserCustomRunnersUi()
    {
        if (UserCustomRunnersSection == null || UserCustomRunnersList == null) return;
        if (!_config.EnableUserRunnerRegistry)
        {
            UserCustomRunnersSection.Visibility = Visibility.Collapsed;
            return;
        }

        UserCustomRunnersSection.Visibility = Visibility.Visible;
        UserCustomRunnersList.ItemsSource = _profiles.Where(p => p.IsUserDefined).ToList();
    }

    private void ReloadRunnerListsKeepingSelection(string? preferredId = null)
    {
        var currentId = preferredId ?? Selected?.Id ?? _config.SelectedRunnerId;
        var loaded = ConfigService.LoadProfiles(_config.EnableUserRunnerRegistry, ShowCustomRunnersError);

        _profiles.Clear();
        _profiles.AddRange(loaded);
        foreach (var id in CustomIds)
        {
            var customProfile = _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            var url = CustomUrl(id);
            if (customProfile != null && !string.IsNullOrWhiteSpace(url))
                customProfile.GitUrl = url;
        }
        ApplyCustomRunnerNames();

        RebuildLaunchList(currentId);
        _ = OnRunnerSelectionChangedAsync();   // the rebuild is silent

        RefreshUserCustomRunnersUi();
        UpdateOneClickState();
        _ = CheckAllRunnersHealthAsync();
    }

    private void AddUserCustomRunner_Click(object sender, RoutedEventArgs e)
    {
        if (!_config.EnableUserRunnerRegistry) return;

        var comboStyle = TryFindResource("ModernComboBox") as Style;
        var templateBox = new ComboBox { Width = 380, Margin = new Thickness(0, 0, 0, 10) };
        if (comboStyle != null) templateBox.Style = comboStyle;
        templateBox.Items.Add(new ComboBoxItem { Tag = null, Content = Localizer.T("Blank GitHub repository (source build)") });
        foreach (var tpl in RunnerRegistryService.BuiltInForkTemplates)
            templateBox.Items.Add(new ComboBoxItem { Tag = tpl, Content = $"{tpl.Name} — {tpl.DefaultRepoUrl}" });
        templateBox.SelectedIndex = 0;

        var nameBox = new TextBox
        {
            Style = (Style)FindResource("ModernTextBox"), MaxLength = 48,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var urlBox = new TextBox
        {
            Style = (Style)FindResource("ModernTextBox"),
            FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 10)
        };
        var deliveryBox = new ComboBox { Width = 380, Margin = new Thickness(0, 0, 0, 6) };
        if (comboStyle != null) deliveryBox.Style = comboStyle;
        deliveryBox.Items.Add(new ComboBoxItem { Tag = RunnerDeliveryKind.GitBuild, Content = Localizer.T("Build from source (git + cargo)") });
        deliveryBox.Items.Add(new ComboBoxItem { Tag = RunnerDeliveryKind.GitHubReleaseExe, Content = Localizer.T("Prebuilt GitHub Release (.exe)") });
        deliveryBox.Items.Add(new ComboBoxItem { Tag = RunnerDeliveryKind.GitHubReleaseZip, Content = Localizer.T("Prebuilt GitHub Release (.zip)") });
        deliveryBox.SelectedIndex = 0;

        templateBox.SelectionChanged += (_, _) =>
        {
            if (templateBox.SelectedItem is ComboBoxItem { Tag: ValueTuple<string, string, string, RunnerDeliveryKind, string> t })
            {
                nameBox.Text = t.Item2;
                urlBox.Text = t.Item3;
                foreach (ComboBoxItem item in deliveryBox.Items)
                    if (item.Tag is RunnerDeliveryKind d && d == t.Item4) { deliveryBox.SelectedItem = item; break; }
            }
        };

        var win = NewDialog(Localizer.T("Add Custom Runner"), 480, 420);
        var ok = new Button { Content = Localizer.T("Add"), Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(20, 8, 20, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Localizer.T("Cancel"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };

        RunnerProfile? created = null;
        ok.Click += (_, _) =>
        {
            try
            {
                var delivery = deliveryBox.SelectedItem is ComboBoxItem { Tag: RunnerDeliveryKind d } ? d : RunnerDeliveryKind.GitBuild;
                created = RunnerRegistryService.CreateFromRepoUrl(nameBox.Text, urlBox.Text, delivery);
                if (_profiles.Any(p => string.Equals(p.Id, created.Id, StringComparison.OrdinalIgnoreCase)))
                    created.Id = $"{created.Id}-{Guid.NewGuid().ToString("N")[..4]}";
                RunnerRegistryService.AddOrUpdateUserRunner(RunnerRegistryService.UserRunnersFilePath, created);
                win.Close();
            }
            catch (Exception ex)
            {
                LocBox.Show(win, ex.Message, Localizer.T("Add Custom Runner"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        cancel.Click += (_, _) => win.Close();

        win.Content = DialogLayout(new UIElement[]
        {
            Txt(Localizer.T("Starter template (optional):")), templateBox,
            Txt(Localizer.T("Runner display name:")), nameBox,
            Txt(Localizer.T("GitHub / Gitea repository URL (https://...):")), urlBox,
            Txt(Localizer.T("Delivery method:")), deliveryBox
        }, ok, cancel);
        win.ShowDialog();

        if (created != null)
            ReloadRunnerListsKeepingSelection(created.Id);
    }

    private void RemoveUserCustomRunner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RunnerProfile profile } || !profile.IsUserDefined) return;
        if (LocBox.Show($"Remove custom runner \"{profile.Name}\" from the registry? Installed files on disk are kept.",
                "Custom Runners", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            RunnerRegistryService.RemoveUserRunner(RunnerRegistryService.UserRunnersFilePath, profile.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowCustomRunnersError(ex.Message);
        }
        ReloadRunnerListsKeepingSelection();
    }

    private static void ShowCustomRunnersError(string message) =>
        LocBox.Show(message, "Custom Runners", MessageBoxButton.OK, MessageBoxImage.Warning);
}
