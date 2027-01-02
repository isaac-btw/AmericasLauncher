// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// The list shows the same cards used by Home and Launch Game. Only the final
// "Add Custom Runner" button sits outside the selection and update models.
public partial class MainWindow
{
    private void ShowSkippedRunnerProfiles(object sender, RoutedEventArgs e)
    {
        Loaded -= ShowSkippedRunnerProfiles;
        var problems = _runnerRegistry.SkippedProfiles.Select(profile =>
        {
            var name = string.IsNullOrWhiteSpace(profile.Name) ? "" : $" ({profile.Name})";
            return $"• {profile.Id}{name} — {Localizer.T(profile.Reason)}";
        });
        var message = Localizer.T("The launcher skipped these profiles because their IDs are reserved.")
            + "\n\n" + string.Join("\n", problems)
            + "\n\n" + Localizer.T("Give each profile a unique ID in the file below, then restart the launcher.")
            + "\n" + ConfigService.RunnerListPath;
        LocBox.Show(this, message, "Reserved runner IDs", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // Display order, excluding the "Add Custom Runner" placeholder.
    private readonly List<RunnerCard> _otherRunners = new();
    private bool _rebuildingOtherRunnersList;

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Existing users keep their Custom Runners: a slot with a URL or a name counts as added.</summary>
    private void MigrateAddedCustomRunners()
    {
        var before = string.Join(",", _config.AddedCustomRunners);
        var added = _config.AddedCustomRunners.Where(RunnerIds.IsCustomSlot).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var migrateNames = added.Count == 0;
        foreach (var id in RunnerIds.CustomSlots)
        {
            if (added.Any(slot => SameId(slot, id))) continue;
            var named = migrateNames && _config.CustomRunnerNames.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n);
            if (!string.IsNullOrWhiteSpace(CustomUrl(id)) || named) added.Add(id);
        }
        _config.AddedCustomRunners = added;
        if (before != string.Join(",", added)) _configService.Save(_config);
    }

    /// <summary>
    /// Put favourites first, preserving the original order in each group. Keep Add Custom Runner
    /// last while a slot is free. Only real runners participate in selection and launch actions.
    /// At startup and after a star click the first row becomes the selection. Adding a custom
    /// runner can instead request a specific row. Callers save the resulting selection.
    /// </summary>
    private void RebuildOtherRunnersList(string? preferredId = null, bool selectFirst = false)
    {
        if (!selectFirst) preferredId ??= _selection.OtherRunnersCard?.RunnerId ?? _config.SelectedRunnerId;

        var cards = _runnerRegistry.OtherRunnerCards(_config.AddedCustomRunners, _config.ShowRetiredRunners);
        _otherRunners.Clear();
        _otherRunners.AddRange(cards.OrderByDescending(card => card.IsFavorite));

        var items = new List<object>(_otherRunners);
        if (_config.AddedCustomRunners.Count < RunnerIds.CustomSlots.Count)
            items.Add(Controls.RunnerTemplateSelector.AddItem);

        // Replacing ItemsSource raises SelectionChanged with an empty selection first.
        _rebuildingOtherRunnersList = true;
        try
        {
            OtherRunnersBox.ItemsSource = items;
            RestoreOtherRunner(preferredId);
            OtherRunnersBox.SelectedItem = _selection.OtherRunnersCard;
        }
        finally { _rebuildingOtherRunnersList = false; }

        UpdateCustomRunnerBlocks();
        SyncPageRunnerStates();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Localizer.Apply(OtherRunnersBox));   // the new cards' tooltips and label
    }

    // Clicking Add Custom Runner can briefly select the placeholder. Restore the previous card
    // until the add button has created a real profile for the settings dialog.
    private void OtherRunnersSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rebuildingOtherRunnersList) return;
        if (OtherRunnersBox.SelectedItem is RunnerCard card)
            SelectOtherRunner(card);
        else
            OtherRunnersBox.SelectedItem = _selection.OtherRunnersCard;
    }

    private void RestoreOtherRunner(string? preferredId)
    {
        var choices = CnfHoldsPage ? _otherRunners.Where(CanRestoreCard).ToList() : _otherRunners;
        if (_selection.OtherRunnersCard is { } current && choices.Contains(current)
            && ((CnfHoldsPage && current.Cnf == CnfActive) || (current.IsLmb && _lmbPanel?.IsBusy == true)))
            preferredId = current.RunnerId;
        _selection.RestoreOtherRunner(choices, preferredId);
    }

    private void SelectOtherRunner(RunnerCard card)
    {
        if (_selection.OtherRunnersCard == card) return;
        if (CnfHoldsPage && card.Cnf != CnfActive)
        {
            OtherRunnersBox.SelectedItem = _selection.OtherRunnersCard;
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_selection.Current?.IsLmb == true && !card.IsLmb && !HideLmbPanel())
        {
            OtherRunnersBox.SelectedItem = _selection.OtherRunnersCard;
            return;
        }
        _selection.SelectOtherRunner(card);
        OtherRunnersBox.SelectedItem = card;
        SaveOtherRunnerSelection();
    }

    private void SaveOtherRunnerSelection()
    {
        if (_selection.OtherRunnersCard is not { } card || _config.SelectedRunnerId == card.RunnerId) return;
        _config.SelectedRunnerId = card.RunnerId;
        _configService.Save(_config);
    }

    // ---- Add / remove Custom Runners ------------------------------------------------------------------------------

    private System.Windows.Controls.StackPanel CustomBlock(string id) => id.ToLowerInvariant() switch
    {
        RunnerIds.Custom2 => CustomRunnerBlock2,
        RunnerIds.Custom3 => CustomRunnerBlock3,
        _ => CustomRunnerBlock1
    };

    /// <summary>Settings > Custom Runners shows a URL block only for added slots (or only <paramref name="only"/>, in the pop-up).</summary>
    private string? _customPopupSlot;   // set while a custom runner's settings pop-up shows its URL block

    private void UpdateCustomRunnerBlocks(string? only = null)
    {
        only ??= _customPopupSlot;
        var first = true;
        foreach (var id in RunnerIds.CustomSlots)
        {
            var show = only != null ? SameId(id, only) : _config.AddedCustomRunners.Contains(id, StringComparer.OrdinalIgnoreCase);
            var block = CustomBlock(id);
            block.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) continue;
            block.Margin = new Thickness(0, first ? 0 : 16, 0, 0);
            first = false;
        }
        if (only == null) CustomRunnerCard.Visibility = _config.AddedCustomRunners.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddCustomRunner_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var free = RunnerIds.CustomSlots.FirstOrDefault(id => !_config.AddedCustomRunners.Contains(id, StringComparer.OrdinalIgnoreCase));
        if (free == null || _runnerRegistry.FindProfile(free) is not { } profile) return;

        var previousId = _selection.OtherRunnersCard?.RunnerId;
        _config.AddedCustomRunners.Add(free);
        _configService.Save(_config);
        RebuildOtherRunnersList(free);
        SaveOtherRunnerSelection();
        var kept = ShowRunnerSettingsPopup(profile, finishSetup: false, isNew: true);   // name and GitHub URL
        if (kept || !string.IsNullOrWhiteSpace(profile.GitUrl)) return;

        // Cancelled (or closed) without a URL: undo the add and go back to the runner that was selected before.
        var (box, status) = CustomUi(free);
        if (box != null) box.Text = "";
        if (status != null) status.Text = "";
        _config.AddedCustomRunners.RemoveAll(x => SameId(x, free));
        _runnerLogs.Remove(free);
        _configService.Save(_config);
        RebuildOtherRunnersList(previousId);
        SaveOtherRunnerSelection();
    }

    /// <summary>Takes a Custom Runner off the list: clears its URL and name. Nothing on disk is deleted.</summary>
    private void RemoveCustomRunner(RunnerProfile profile)
    {
        var id = profile.Id;
        _runnerLogs.Remove(id);
        SetCustomUrl(id, "");
        _config.InstalledVersions.Remove(id);
        _customReleases.Invalidate(profile.Id);
        profile.GitUrl = "";
        var (box, status) = CustomUi(id);
        if (box != null) box.Text = "";
        if (status != null) status.Text = "";

        _config.CustomRunnerNames.Remove(id);
        profile.SetCustomName(null);
        _config.AddedCustomRunners.RemoveAll(x => SameId(x, id));
        _config.FavoriteRunnerIds.RemoveAll(x => SameId(x, id));
        if (_runnerRegistry.FindCard(id) is { } card)
        {
            card.IsFavorite = false;
            card.Logo = null;
        }
        profile.HealthState = RunnerHealthState.NotInstalled;
        if (SameId(_config.OneClickRunnerId, id))
        {
            _config.OneClickRunnerId = "";
            _quickPlayUpdateReady = false;
        }
        _configService.Save(_config);

        RebuildOtherRunnersList(selectFirst: true);
        UpdateOneClickState();
        SaveOtherRunnerSelection();
    }

    // Removed custom slots still have profiles in runners.json. Only active slots
    // should appear in launch options or have their files checked in the background.
    private IEnumerable<RunnerProfile> ActiveExecutableProfiles => _runnerRegistry.ExecutableProfiles
        .Where(profile => !profile.IsCustom || _config.AddedCustomRunners.Contains(profile.Id, StringComparer.OrdinalIgnoreCase));

    private void RefreshRunnerCards()
    {
        foreach (var runner in Enum.GetValues<CnfRunner>()) UpdateCnfCard(runner);
        RefreshLmbCard();

        // A build can finish after the user has selected another card.
        foreach (var profile in ActiveExecutableProfiles)
            RunnerService.RefreshLocalHealth(profile, RunnerInstalled(profile));

        foreach (var card in _launchGameCards.Values)
            card.RefreshStatus(_selection.Current == card.Runner);
    }

    private static bool IsMiniXs(RunnerProfile? profile) => profile?.Definition.Id == RunnerIds.MiniXs;
    private static bool IsFoxHound(RunnerProfile? profile) => profile?.Definition.Id == RunnerIds.FoxHound;
    private static bool IsReVIctory(RunnerProfile? profile) => profile?.Definition.Id == RunnerIds.ReVictory;

    private bool CardInstalled(RunnerCard card) => card switch
    {
        { IsLmb: true } => LmbService.IsInstalled,
        { Cnf: { } runner } => CnfFilesPresentIn(CnfFolderFor(runner)),
        { Profile: { } profile } => RunnerInstalled(profile),
        _ => false
    };

    private bool RunnerInstalled(RunnerProfile profile)
    {
        if (profile.Definition.Cnf is { } runner) return CnfFilesPresentIn(CnfFolderFor(runner));
        return DedicatedActionsFor(profile)?.IsInstalled() ?? _runners.IsInstalled(profile);
    }

    /// <summary>Returns the executable path and installed tag used to detect a changed installation during a check.</summary>
    private (string Exe, string Tag) PageRunnerFiles(RunnerProfile profile)
    {
        var actions = GetPageRunnerActions(profile);
        return (actions.GetExecutablePath(), actions.GetVersionTag());
    }

    // Keep an update badge only while the same executable and version are installed.
    private readonly Dictionary<RunnerProfile, (string Exe, string Tag)> _pageUpdates = new();

    /// <summary>Reflects a single runner's release check on its card using the same tag comparison as the batch.</summary>
    private void UpdatePageRelease(RunnerProfile profile, string latestTag)
    {
        var status = RunnerUpdateCheck.CompareTags(PageRunnerFiles(profile).Tag, latestTag);
        SetPageUpdate(profile, status == UpdateStatus.UpdateAvailable);
    }

    /// <summary>Records or clears the pending update for this installation and refreshes the badge immediately.</summary>
    private void SetPageUpdate(RunnerProfile profile, bool available)
    {
        if (available) _pageUpdates[profile] = PageRunnerFiles(profile);
        else _pageUpdates.Remove(profile);
        RefreshPageCardState(profile);
    }

    /// <summary>Keeps the update badge across redraws until the installation disappears or its path or tag changes.</summary>
    private void RefreshPageCardState(RunnerProfile profile)
    {
        if (!RunnerInstalled(profile))
        {
            _pageUpdates.Remove(profile);
            profile.HealthState = RunnerHealthState.NotInstalled;
            return;
        }

        if (_pageUpdates.TryGetValue(profile, out var files) && files == PageRunnerFiles(profile))
        {
            profile.HealthState = RunnerHealthState.UpdateAvailable;
            return;
        }

        _pageUpdates.Remove(profile);
        profile.HealthState = RunnerHealthState.UpToDate;
    }

    /// <summary>
    /// Refreshes page runner badges after navigation or a change to an installation.
    /// A pending update stays visible when the list is rebuilt or the selected card changes.
    /// </summary>
    private void SyncPageRunnerStates()
    {
        if (_config == null || _profiles == null) return;   // a page updated its state before the list exists
        _ = RefreshMiniXsPageAsync();   // MiniXS: its runtime check (the card's Play and yellow dot) is read again
        foreach (var profile in _runnerRegistry.DedicatedProfiles)
            RefreshPageCardState(profile);
        if (DedicatedActionsFor(SelectedProfile) != null) UpdatePageRunnerUi();
    }

    /// <summary>
    /// Restore the shared controls when leaving a dedicated download. On a
    /// dedicated card, Play becomes Install until an executable is available.
    /// </summary>
    private void UpdatePageRunnerUi()
    {
        ApplyPageRunnerUi();
        // Even after navigation or a list rebuild selects another card, the primary button stops the running game.
        if (_launchCts != null && LaunchButton != null)
        {
            SetLaunchButtonAction(RunnerPrimaryAction.Stop);
            LaunchButton.IsEnabled = !_stopRequested;   // clickable until it was clicked once (LaunchButtonEnabled)
        }
    }

    private void ApplyPageRunnerUi()
    {
        if (PageRunnerOpenButton == null || UninstallButton == null) return;
        TequilaUninstallButton.Visibility = Visibility.Collapsed;   // ApplyTequilaCardLayout shows it
        UninstallButton.Visibility = Visibility.Collapsed;
        // Profiles with shared install controls return early, so clear MiniXS controls before choosing the new layout.
        if (!IsMiniXs(SelectedProfile))
        {
            MiniXsInstallMenu.IsOpen = false;
            MiniXsCardRows.Visibility = Visibility.Collapsed;
            MiniXsNotesCard.Visibility = Visibility.Collapsed;
            MiniXsConsoleSwitch.Visibility = Visibility.Collapsed;
        }

        var profile = SelectedProfile;
        var actions = DedicatedActionsFor(profile);
        var isFoxHound = IsFoxHound(profile);
        CustomReleaseButton.Visibility = Visibility.Collapsed;   // Custom Runners with releases only (set below)
        // The menu beside Play opens a dedicated runner's settings. ReVIctory's gear holds its delete actions instead.
        RunnerGearButton.Visibility = profile != null && (actions == null || IsReVIctory(profile)) ? Visibility.Visible : Visibility.Collapsed;
        RunnerGearButton.ToolTip = actions != null ? "More options" : "Launch options for this runner";
        LaunchButton.ToolTip = isFoxHound && FoxHoundInstalled
            ? "Starts Foxhound.exe. Its settings (resolution, DLSS, folders ...) are in its own window." : null;
        LaunchButton.Style = (Style)FindResource("PlayButton");
        if (actions == null || profile == null)
        {
            // Dedicated downloads hide these controls until their first installation.
            VersionText.Visibility = Visibility.Visible;
            PageRunnerOpenButton.Visibility = Visibility.Collapsed;
            RunnerCheckButton.Visibility = Visibility.Visible;
            BindReleasesLink(PageRunnerReleasesButton, null);
            PageRunnerNoteText.Visibility = Visibility.Collapsed;
            RunnerGithubButton.Visibility = Visibility.Visible;
            SyncRunnerCheckButton();
            System.Windows.Data.BindingOperations.ClearBinding(RunnerColorLegendText, TextBlock.TextProperty);
            ApplyCustomReleaseButton();
            ApplyPrimaryAction(profile);
            ApplySourceUninstallButton();
            ApplyNativeLauncherButton(profile, !RunnerOperationInProgress);
            ApplyRunnerMenu(profile, !RunnerOperationInProgress);
            SyncActionDock(LaunchActionDock);
            return;
        }

        var installed = actions.IsInstalled();
        var busy = actions.IsBusy();
        var running = actions.IsRunning();
        var versionTag = actions.GetVersionTag();
        var idle = !busy && !running && _launchCts == null;
        var isDarner = IsDarnerProfile(profile);

        UpdateSourceButton.Visibility = Visibility.Collapsed;
        RunnerGithubButton.Visibility = Visibility.Collapsed;
        PageRunnerOpenButton.Visibility = IsMiniXs(profile) ? Visibility.Visible : Visibility.Collapsed;   // Only MiniXS exposes the legacy Open page link.
        DarnerActionDock.Visibility = isDarner ? Visibility.Visible : Visibility.Collapsed;
        if (isDarner) UpdateDarnerButtons();
        RunnerCheckButton.Visibility = installed && !isDarner ? Visibility.Visible : Visibility.Collapsed;
        SyncRunnerCheckButton();
        BindReleasesLink(PageRunnerReleasesButton, actions.ReleasesUrl);
        PageRunnerNoteText.Visibility = Visibility.Collapsed;
        // Darner and ReVIctory run inside the launcher: while one runs, the primary button stops it.
        var primaryAction = actions.GetPrimaryAction(installed, running);
        if (_launchCts == null) SetLaunchButtonAction(primaryAction, actions.PlayLabel);
        LaunchButton.IsEnabled = idle || primaryAction == RunnerPrimaryAction.Stop;
        // Darner's Install goes to its page; FoxHound's and ReVIctory's opens their menu here (Install last / Install old).
        InstallButton.Content = InstallLabel(installed);
        InstallButton.Tag = "\uE896";
        InstallButton.ToolTip = actions.InstallToolTip;
        InstallButton.Visibility = installed && !isDarner ? Visibility.Visible : Visibility.Collapsed;   // not installed: the primary button installs
        InstallButton.IsEnabled = idle;
        var canUninstall = actions.Uninstall is { } removal && _storage.CanRemoveFromCard(removal);
        UninstallButton.Visibility = installed && canUninstall && RunnerService.LinkedExe(profile) == null
            ? Visibility.Visible : Visibility.Collapsed;
        UninstallButton.IsEnabled = idle;
        ApplyNativeLauncherButton(profile, idle);
        ApplyRunnerMenu(profile, (installed || IsMiniXs(profile)) && idle);   // MiniXS can get its runtime files first

        // Darner and MiniXS bind this line to live controls. A different card
        // must never keep receiving progress from the previous runner.
        System.Windows.Data.BindingOperations.ClearBinding(RunnerColorLegendText, TextBlock.TextProperty);
        actions.ShowStatus(installed);
        // Only a real version is worth a line; "not installed" is already said above and "unknown" says nothing.
        var hasVersion = installed && !string.IsNullOrWhiteSpace(versionTag);
        VersionText.Text = hasVersion ? "Emulator version: " + versionTag : "";
        VersionText.Visibility = hasVersion ? Visibility.Visible : Visibility.Collapsed;
        SyncActionDock(LaunchActionDock);
        if (IsMiniXs(profile)) MiniXsApplyLaunchUi(installed, idle);
        SetupCheckButton.Visibility = Visibility.Collapsed;
        if (profile?.Definition.Id == RunnerIds.Tequila) ApplyTequilaCardLayout(installed, idle, versionTag);
        if (running) SetStatus("Running...", "Accent.Light");
        else if (busy) SetStatus("Working...", "Accent.Light");
        else if (installed) SetStatus("Installed", "Status.SuccessVivid");
        else SetStatus("Not installed", "Text.StatusIdle");
    }

    private void ShowDarnerStatus(bool installed)
    {
        // Darner fills the status line when its page opens for the first time.
        RunnerColorLegendText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text))
        {
            Source = DarnerStatusText,
            Converter = new FallbackText(Localizer.T(installed ? "Installed" : "Not installed yet. Click Install."))
        });
    }

    private void ApplySourceUninstallButton()
    {
        UninstallButton.Visibility = SelectedProfile is { } profile && _runners.IsInstalled(profile) && _storage.CanRemoveBuild(profile)
            ? Visibility.Visible : Visibility.Collapsed;
        UninstallButton.IsEnabled = !RunnerOperationInProgress;
    }

    /// <summary>Shows the bound text, or the fallback while that text is still empty.</summary>
    private sealed class FallbackText(string fallback) : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
            value is string s && s.Trim().Length > 0 ? s : fallback;
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => System.Windows.Data.Binding.DoNothing;
    }

    private string? DarnerSettingsIniPath()
    {
        var data = DarnerFolders.Read(DarnerInstallFolder).Data
            ?? Path.Combine(DarnerFolders.DefaultHome, "data");
        var preferred = Path.Combine(data, "7952987A", "settings.ini");
        if (File.Exists(preferred)) return preferred;
        if (!Directory.Exists(data)) return preferred;
        try
        {
            return Directory.EnumerateDirectories(data)
                .Select(dir => Path.Combine(dir, "settings.ini"))
                .FirstOrDefault(File.Exists) ?? preferred;
        }
        catch { return preferred; }
    }

    private void DarnerGameSettings_Click(object sender, RoutedEventArgs e)
    {
        var iniPath = DarnerSettingsIniPath();
        var hasIni = !string.IsNullOrEmpty(iniPath) && File.Exists(iniPath);
        var f1Path = NvSettingsPath();
        var hasF1 = File.Exists(f1Path);

        if (!hasIni && !hasF1)
        {
            LocBox.Show(
                "Darner has not created its settings files yet. Start the game once (Launch Game), then open Game Settings again.",
                BuiltInRunners.Darner.Title + " - Game Settings", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var iniSavers = new List<Action>();
        var f1Pending = new Dictionary<string, string>(StringComparer.Ordinal);
        var f1Savers = new List<Action>();
        var sections = new List<SettingsSectionTab>();

        if (hasIni)
        {
            var text = File.ReadAllText(iniPath!);
            var rows = CnfIni.Rows(text).Where(r => r.Setting != null)
                .GroupBy(r => (r.Section, r.Key)).Select(g => g.Last()).ToList();

            foreach (var grp in rows.GroupBy(r => r.Section).OrderBy(g => g.Key == "picture" ? 0 : g.Key == "layer" ? 1 : 2))
            {
                var tabRows = new List<SettingsControlRow>();
                foreach (var row in grp)
                {
                    var setting = row.Setting!;
                    var (section, key, stored) = (row.Section, row.Key, row.Value);
                    if (setting.FreeForm)
                    {
                        var field = new TextBox
                        {
                            Style = (Style)FindResource("ModernTextBox"),
                            Width = 225,
                            Height = 32,
                            Padding = new Thickness(10, 4, 10, 4),
                            VerticalContentAlignment = VerticalAlignment.Center,
                            Text = stored,
                            ToolTip = setting.Hint,
                        };
                        iniSavers.Add(() =>
                        {
                            var value = field.Text.Trim();
                            if (value.Length == 0) value = "default";
                            if (!string.Equals(value, stored, StringComparison.Ordinal))
                            {
                                CnfIni.Save(iniPath!, section, key, value, stored);
                                stored = value;
                            }
                        });
                        tabRows.Add(BuildIniSettingRow(setting.Label, setting.Hint, field, key));
                    }
                    else
                    {
                        var box = new ComboBox
                        {
                            Style = (Style)FindResource("ModernComboBox"),
                            Width = 225,
                            Height = 32,
                            Padding = new Thickness(10, 4, 10, 4),
                            ToolTip = setting.Hint,
                        };
                        foreach (var (value, label) in setting.Values)
                            box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                        ComboBoxItem? match = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == stored);
                        if (match == null)
                        {
                            match = new ComboBoxItem { Content = stored, Tag = stored };
                            box.Items.Add(match);
                        }
                        box.SelectedItem = match;
                        iniSavers.Add(() =>
                        {
                            if (box.SelectedItem is ComboBoxItem { Tag: string value } && !string.Equals(value, stored, StringComparison.Ordinal))
                            {
                                CnfIni.Save(iniPath!, section, key, value, stored);
                                stored = value;
                            }
                        });
                        tabRows.Add(BuildIniSettingRow(setting.Label, setting.Hint, box, key));
                    }
                }

                if (tabRows.Count > 0)
                {
                    var (id, title, subtitle, icon) = grp.Key switch
                    {
                        "picture" => ("picture", "Picture", "Display, upscaling and visual options from settings.ini.", "\uE790"),
                        "layer" => ("layer", "Layer", "Rendering layer options from settings.ini.", "\uE7B8"),
                        "untested" => ("untested", "Untested", "Experimental engine flags read by the title from settings.ini.", "\uE90F"),
                        _ => (grp.Key, FormatSettingChoice(grp.Key), $"Section [{grp.Key}] from settings.ini.", "\uE713"),
                    };
                    sections.Add(new SettingsSectionTab(id, title, subtitle, icon, tabRows));
                }
            }
        }

        if (hasF1)
        {
            var f1Values = NvReadSettings();
            foreach (var grp in NvOtherSettings.All.GroupBy(d => d.Group))
            {
                var tabRows = new List<SettingsControlRow>();
                foreach (var def in grp)
                {
                    var current = f1Values.TryGetValue(def.Key, out var v) ? v : def.Default;
                    if (def.IsText)
                    {
                        var field = new TextBox
                        {
                            Style = (Style)FindResource("ModernTextBox"),
                            Width = 225,
                            Height = 32,
                            Padding = new Thickness(10, 4, 10, 4),
                            VerticalContentAlignment = VerticalAlignment.Center,
                            Text = current,
                            ToolTip = def.Hint,
                        };
                        f1Savers.Add(() => f1Pending[def.Key] = field.Text.Trim());
                        tabRows.Add(BuildIniSettingRow(def.Label, def.Hint, field, def.Key));
                    }
                    else
                    {
                        var box = new ComboBox
                        {
                            Style = (Style)FindResource("ModernComboBox"),
                            Width = 225,
                            Height = 32,
                            Padding = new Thickness(10, 4, 10, 4),
                            ToolTip = def.Hint,
                        };
                        ComboBoxItem? match = null;
                        foreach (var (val, lbl) in def.Values)
                        {
                            var item = new ComboBoxItem { Content = lbl, Tag = val };
                            box.Items.Add(item);
                            if (match == null && string.Equals(val, current, StringComparison.Ordinal))
                                match = item;
                        }
                        if (match == null && def.Values.Length > 0)
                        {
                            var extra = new ComboBoxItem { Content = current, Tag = current };
                            box.Items.Add(extra);
                            match = extra;
                        }
                        box.SelectedItem = match;
                        f1Savers.Add(() =>
                        {
                            if (box.SelectedItem is ComboBoxItem { Tag: string val })
                                f1Pending[def.Key] = val;
                        });
                        tabRows.Add(BuildIniSettingRow(def.Label, def.Hint, box, def.Key));
                    }
                }

                var (id, icon) = grp.Key switch
                {
                    "Controls and display" => ("f1-controls", "\uE7FC"),
                    "Screen effects" => ("f1-effects", "\uE706"),
                    "Frame generation" => ("f1-fg", "\uE768"),
                    "Picture" => ("f1-picture", "\uE7EB"),
                    "Performance (advanced)" => ("f1-perf", "\uE9D9"),
                    "Memory" => ("f1-memory", "\uE964"),
                    "Tools" => ("f1-tools", "\uE90F"),
                    _ => ("f1-" + grp.Key.ToLowerInvariant().Replace(' ', '-'), "\uE713"),
                };
                sections.Add(new SettingsSectionTab(id, grp.Key, "F1 menu setting saved to darner-settings.txt. Applies on next launch.", icon, tabRows));
            }
        }

        if (sections.Count == 0)
        {
            LocBox.Show(
                "No recognized settings were found in Darner's settings files.",
                BuiltInRunners.Darner.Title + " - Game Settings", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var subtitlePath = hasIni && hasF1 ? $"{iniPath}  •  {f1Path}" : (hasIni ? iniPath! : f1Path);
        var win = ShowSidebarSettingsDialog(
            BuiltInRunners.Darner.Title + " - Game Settings",
            subtitlePath,
            "Changes are written only when you click Save. Applies on the next launch.",
            sections,
            onSave: status =>
            {
                try
                {
                    foreach (var save in iniSavers) save();
                    if (hasF1 && f1Savers.Count > 0)
                    {
                        foreach (var save in f1Savers) save();
                        var lines = File.ReadAllLines(f1Path).ToList();
                        foreach (var (key, val) in f1Pending)
                        {
                            var idx = lines.FindLastIndex(l =>
                            {
                                var eq = l.IndexOf('=');
                                return eq > 0 && string.Equals(l[..eq].Trim(), key, StringComparison.Ordinal);
                            });
                            if (val.Length == 0)
                            {
                                if (idx >= 0) lines.RemoveAt(idx);
                            }
                            else if (idx >= 0)
                                lines[idx] = $"{key}={val}";
                            else
                                lines.Add($"{key}={val}");
                        }
                        File.WriteAllLines(f1Path, lines);
                        _nvFileStamp = NvSettingsStamp();
                    }
                    status.Text = "Saved!";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    DarnerLog($"Game settings: {ex.Message}");
                    status.Text = "Save failed: " + ex.Message;
                }
            },
            onOpenFile: status =>
            {
                var target = hasIni ? iniPath! : f1Path;
                if (!File.Exists(target))
                {
                    status.Text = "Settings file not found.";
                    return;
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
            });
        win.ShowDialog();
    }

    private void FoxHoundSettings_Click(object sender, RoutedEventArgs e)
    {
        LoadFoxSettings();
        ShowSettingsDialog(FoxSettingsExpander, BuiltInRunners.FoxHound.Title, "Settings");
    }

    /// <summary>Opens a page's settings in a pop-up, as CNF's Game Settings does: the expander's controls move into the
    /// window while it is open and go back when it closes, so their handlers and saving stay the same.</summary>
    private void ShowSettingsDialog(Expander host, string runner, string title)
    {
        if (host.Content is not UIElement content) return;
        host.Content = null;
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 8, 0), Content = content
        };
        var heading = new TextBlock
        {
            Text = title, FontFamily = (System.Windows.Media.FontFamily)FindResource("Font.Display"),
            FontSize = (double)FindResource("Type.Subtitle"), FontWeight = FontWeights.SemiBold, Foreground = Themed("Text.Heading")
        };
        var subtitle = new TextBlock
        {
            Text = runner, FontSize = (double)FindResource("Type.Small"), Foreground = Themed("Text.Muted"), Margin = new Thickness(0, 2, 0, 16)
        };
        var close = new Button { Content = "Close", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(22, 8, 22, 8), IsCancel = true };
        var win = NewDialog($"{runner}: {Localizer.T(title)}", 980, 800);
        win.MinWidth = 700;
        win.MinHeight = 460;
        var grid = new Grid { Margin = new Thickness(24, 20, 20, 20) };
        for (var i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        grid.Children.Add(heading);
        Grid.SetRow(subtitle, 1); grid.Children.Add(subtitle);
        Grid.SetRow(scroller, 2); grid.Children.Add(scroller);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        bar.Children.Add(close);
        Grid.SetRow(bar, 3); grid.Children.Add(bar);
        win.Content = grid;
        close.Click += (_, _) => win.Close();
        win.Closed += (_, _) => { scroller.Content = null; host.Content = content; };
        win.ShowDialog();
    }

    /// <summary>Show a short status and matching dot on the banner.</summary>
    private static void SetPagePill(TextBlock pill, System.Windows.Shapes.Ellipse dot, System.Windows.Shapes.Ellipse lineDot,
                                    bool running, bool busy, bool installed)
    {
        var (text, key) = running ? ("Running...", "Accent.Light")
            : busy ? ("Working...", "Accent.Light")
            : installed ? ("Installed", "Status.SuccessVivid")
            : ("Not installed", "Text.StatusIdle");
        pill.Text = text;
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
        lineDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
    }

    private static void SyncActionDock(Border dock)
    {
        var any = dock.Child is Panel panel && panel.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible);
        dock.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void BindReleasesLink(Button button, string? url)
    {
        button.Tag = url;
        button.Visibility = string.IsNullOrWhiteSpace(url) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RunnerReleases_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url }) ExternalLink.Open(url);
    }

    private void DarnerReleases_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(DarnerReleasesUrl);

    private void PageRunnerOpen_Click(object sender, RoutedEventArgs e)
    {
        // The MiniXS card still exposes Open page in XAML. This handler currently performs no navigation.
    }

    // ---- Favourites ----------------------------------------------------------------------------------------------

    private void ToggleFavorite_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;   // not a click on the card
        if (sender is not Button { Tag: RunnerCard card }) return;

        var nowFavorite = ToggleRunnerFavorite(card);

        RebuildOtherRunnersList(selectFirst: true);
        SaveOtherRunnerSelection();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (OtherRunnersBox.ItemContainerGenerator.ContainerFromItem(card) is not DependencyObject container) return;
            if (FindByName<System.Windows.Controls.Button>(container, "StarButton") is not { } star) return;
            star.Focus();   // the card was rebuilt: keep keyboard and controller focus on its star
            if (nowFavorite) PopStar(star);
        });
    }

    /// <summary>
    /// Clicking the current card requests an update check even though selection stays the same.
    /// Wait for the list to process the click before checking which runner owns the buttons.
    /// </summary>
    private void OtherRunnersBox_CardClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1) return;   // the second click of a double-click is not another request
        Dispatcher.BeginInvoke(RunnerOpened, System.Windows.Threading.DispatcherPriority.Background);   // also the card already selected
        for (var d = e.OriginalSource as DependencyObject; d != null && d != OtherRunnersBox;
             d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;   // the star and the card's other buttons
            if (d is ListBoxItem { DataContext: RunnerCard card })
            {
                var alreadySelected = card == _selection.Current;
                Dispatcher.BeginInvoke(() => CheckClickedCard(card, alreadySelected), DispatcherPriority.Background);
                return;
            }
        }
    }

    /// <summary>A short scale pop on the star that was just filled (skipped when Windows animations are off).</summary>
    private static void PopStar(FrameworkElement star)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var scale = new ScaleTransform(1, 1);
        star.RenderTransformOrigin = new Point(0.5, 0.5);
        star.RenderTransform = scale;
        var pop = new DoubleAnimationUsingKeyFrames();
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && fe.Name == name) return fe;
            if (FindByName<T>(child, name) is { } found) return found;
        }
        return null;
    }
}
