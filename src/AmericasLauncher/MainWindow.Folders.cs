// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow
{
    private void ManageFolders_Click(object sender, RoutedEventArgs e)
    {
        FoldersNavButton.IsChecked = true;
        FolderRunnerFilter.SelectedIndex = 0;
        FoldersView.ScrollToTop();
    }

    private void ShowStorage_Click(object sender, RoutedEventArgs e)
    {
        StorageExpander.IsExpanded = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (StorageExpander.IsVisible && StorageExpander.IsExpanded)
                FoldersView.ScrollToVerticalOffset(FoldersView.VerticalOffset + StorageExpander.TranslatePoint(new Point(), FoldersView).Y - 12);
        });
    }

    private void FoldersRefresh_Click(object sender, RoutedEventArgs e) => RefreshFoldersPage();

    private sealed record FolderGroup(string Id, string Name, FolderState State, Action<StackPanel>? AddRoot = null)
    {
        public bool Installed => State == FolderState.Available;
    }

    private static FolderState RunnerFolderState(string folder, bool installed)
    {
        var state = StorageScan.CheckFolder(folder);
        return state == FolderState.Available && !installed ? FolderState.Missing : state;
    }

    private static FolderState CnfFolderState(string folder)
    {
        var state = StorageScan.CheckFolder(folder);
        if (state != FolderState.Available) return state;
        // The runner markers are under bin. Saves and mods alone do not indicate an install.
        return RunnerFolderState(Path.Combine(folder, "bin"), CnfFilesPresentIn(folder));
    }

    private readonly HashSet<string> _expandedFolderRunners = [];

    private void FolderRunnerFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FoldersPanel == null || FolderRunnerFilter.SelectedValue is not string selected) return;
        foreach (Border row in FoldersPanel.Children)
        {
            var id = (string)row.Tag;
            row.Visibility = selected.Length == 0 || selected == id ? Visibility.Visible : Visibility.Collapsed;
            ((Expander)row.Child).IsExpanded = selected.Length == 0 ? _expandedFolderRunners.Contains(id) : selected == id;
        }
    }

    private void AddRunnerGroup(FolderGroup group, Action<StackPanel> addPaths)
    {
        var title = Localizer.T(group.Name);
        var unavailable = group.State == FolderState.Unavailable;
        var status = Localizer.T(unavailable ? "Folder unavailable" : group.Installed ? "Installed" : "Not installed");
        FolderRunnerFilter.Items.Add(new ComboBoxItem { Tag = group.Id, Content = title });
        var header = new DockPanel();
        header.Children.Add(new System.Windows.Shapes.Ellipse { Tag = group.Installed, Style = (Style)FindResource("FolderDot") });
        var state = new TextBlock { Text = status, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Themed(unavailable ? "Status.Attention" : group.Installed ? "Status.SuccessText" : "Text.Muted"),
            Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(state, Dock.Right);
        header.Children.Add(state);
        header.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("FolderRowTitle"), TextWrapping = TextWrapping.Wrap });
        var expander = new Expander { Header = header, Style = (Style)FindResource("CardExpanderStyle") };
        AutomationProperties.SetAutomationId(expander, "FolderRunner_" + group.Id);
        AutomationProperties.SetName(expander, title + ", " + status);
        // Only construct path boxes and action buttons for a runner the user opens.
        // Filtering opens one runner without changing the user's choices in All runners.
        expander.Expanded += (_, _) =>
        {
            if (FolderRunnerFilter.SelectedIndex == 0) _expandedFolderRunners.Add(group.Id);
            if (expander.Content != null) return;
            var panel = new StackPanel { Tag = group.Id };
            group.AddRoot?.Invoke(panel);
            addPaths(panel);
            expander.Content = panel;
        };
        expander.Collapsed += (_, _) =>
        {
            if (FolderRunnerFilter.SelectedIndex == 0) _expandedFolderRunners.Remove(group.Id);
        };
        FoldersPanel.Children.Add(new Border
        {
            Tag = group.Id, Child = expander, Padding = new Thickness(18, 9, 14, 9),
            BorderBrush = Themed("Border.Divider"), BorderThickness = new Thickness(0, FoldersPanel.Children.Count == 0 ? 0 : 1, 0, 0)
        });
    }

    private void RefreshFoldersPage()
    {
        if (FoldersPanel == null) return;
        var selected = FolderRunnerFilter.SelectedValue as string;
        FolderRunnerFilter.Items.Clear();
        DefaultFoldersPanel.Children.Clear();
        FoldersPanel.Children.Clear();
        var locations = Locations();
        void PathsFor(StackPanel panel, string group)
        {
            foreach (var entry in locations.Where(c => c.Group == group))
            {
                var move = entry.Save != null && entry.AllowMove;
                if (entry.Kind == FolderKind.Runners)
                    move = SourceProfiles.Any(p => !RunnerService.SourceFolders.ContainsKey(p.Id) && Directory.Exists(RunnerService.SourceDir(p)));
                AddFolderSection(panel, entry.Kind == FolderKind.Source ? "Source and builds" : entry.Label,
                    entry.Folder, entry.Kind == FolderKind.Source ? null : entry.Note,
                    entry.Save == null ? null : () => ChangeLocation(entry, false, false),
                    move ? () => ChangeLocation(entry, true, false) : null,
                    entry.Save != null && entry.IsCustom ? () => ChangeLocation(entry, false, true) : null,
                    browse: true);
            }
            if (group == RunnerCache.Darner) AddDarnerDataFolders(panel);
        }

        FolderRunnerFilter.Items.Add(new ComboBoxItem { Tag = "", Content = Localizer.T("All runners") });
        PathsFor(DefaultFoldersPanel, "");
        var groups = new List<FolderGroup>();
        foreach (var runner in new[] { CnfRunner.Community, CnfRunner.Original, CnfRunner.Amd, CnfRunner.Gimzzy })
        {
            var folder = CnfFolderFor(runner);
            var fixedFolder = runner == CnfRunner.Gimzzy;
            var state = CnfFolderState(folder);
            groups.Add(new(runner.ToString(), CnfDisplayName(runner), state, panel =>
                AddFolderSection(panel, "Runner folder", folder, state == FolderState.Available ? CnfBuildInfo(folder) : null,
                fixedFolder ? null : () => { ShowCnfRunner(runner); CnfCheckFolder_Click(this, new RoutedEventArgs()); },
                fixedFolder ? null : () => { ShowCnfRunner(runner); CnfMoveFolder_Click(this, new RoutedEventArgs()); },
                fixedFolder || SameFolder(folder, CnfDefaultFolderOf(runner)) ? null : () => ResetCnfFolder(runner),
                moveWhenMissing: !fixedFolder)));
        }

        FolderState Built(string id) => _profiles.FirstOrDefault(p => p.Id == id) is { } profile
            ? RunnerFolderState(RunnerService.SourceDir(profile), RunnerInstalled(profile)) : FolderState.Missing;
        groups.Add(new("vodka", "Vodka", Built("vodka"), panel => AddFolderSection(panel,
            _config.RunnerCacheFolders.ContainsKey("vodka") ? "Save and Mods" : "Saves, cache and mods",
            RunnerService.VodkaRootDirectory, null, AddVodkaFolder, MoveVodkaFolder,
            string.IsNullOrWhiteSpace(RunnerService.VodkaRoot) ? null : () => ConfirmVodkaFolder(RunnerService.DefaultVodkaRoot),
            moveWhenMissing: true)));
        groups.Add(new(RunnerCache.Darner, "Darner", RunnerFolderState(_config.NvidiaFolder, NvidiaInstalled),
            panel => AddReleaseFolder(panel, RunnerCache.Darner, "Darner", _config.NvidiaFolder, "darner.exe")));
        groups.Add(new(RunnerCache.MiniXs, "MiniXS", RunnerFolderState(MiniXsService.Dir, MiniXsService.IsInstalled), panel =>
            AddFolderSection(panel, "Runner folder", MiniXsService.Dir, null, () => SetMiniXsLocation(false), MoveMiniXsFolder,
                string.IsNullOrWhiteSpace(MiniXsService.BaseFolder) ? null : () => SetMiniXsLocation(false, reset: true),
                moveWhenMissing: true, browse: true)));
        groups.Add(new("foxhound", "FoxHound", RunnerFolderState(FoxHoundRoot, FoxHoundInstalled), panel =>
            AddFolderSection(panel, "Runner folder", FoxHoundRoot, null, () => SetFoxHoundLocation(false), MoveFoxHoundFolder,
                string.IsNullOrWhiteSpace(FoxHoundFolderOverride) ? null : () => SetFoxHoundLocation(false, reset: true))));
        groups.Add(new(RunnerCache.ReVIctory, "ReVIctory", RunnerFolderState(_config.ReVIctoryFolder, ReVIctoryInstalled),
            panel => AddReleaseFolder(panel, RunnerCache.ReVIctory, "ReVIctory", _config.ReVIctoryFolder, "victory.exe")));
        foreach (var source in locations.Where(l => l.Kind == FolderKind.Source && l.Group != "vodka"))
            groups.Add(new(source.Group, source.Label, Built(source.Group)));

        foreach (var group in groups.OrderByDescending(g => g.Installed).ThenBy(g => Localizer.T(g.Name), StringComparer.CurrentCultureIgnoreCase))
            AddRunnerGroup(group, panel => PathsFor(panel, group.Id));
        FolderRunnerFilter.SelectedValue = selected ?? "";
        if (FolderRunnerFilter.SelectedIndex < 0) FolderRunnerFilter.SelectedIndex = 0;
        if (StorageExpander.IsExpanded && FoldersView.Visibility == Visibility.Visible) _ = ScanStorageAsync(locations);
    }

    private void AddDarnerDataFolders(StackPanel panel)
    {
        var data = DarnerDataHome();
        var modsHome = VictoryHome();
        if (SameFolder(data, Path.Combine(modsHome, "data")))
            AddFolderSection(panel, "Darner saves and mods", modsHome, null, null, null);
        else
        {
            AddFolderSection(panel, "Save", data ?? "", null, null, null);
            AddFolderSection(panel, "Mods", Path.Combine(modsHome, "mods"), null, null, null);
        }
    }


    /// <summary>True when the game files of a CNF runner are in the folder (the same check as Installed).</summary>
    private static bool CnfRunnerInstalled(string folder) => CnfFilesPresentIn(folder);

    /// <summary>"Build: vX.Y.Z" from the version on the first line of BUILD.txt for an installed runner.</summary>
    private static string CnfBuildInfo(string folder)
    {
        string first;
        try { first = File.ReadLines(Path.Combine(folder, "BUILD.txt")).FirstOrDefault() ?? ""; }
        catch { first = ""; }
        var m = System.Text.RegularExpressions.Regex.Match(first, @"v?\d+(?:\.\d+)+");
        return "Build: " + (m.Success ? m.Value : "unknown");
    }

    private void AddFolderSection(StackPanel panel, string title, string folder, string? info,
        Action? add, Action? move, Action? reset = null, bool moveWhenMissing = false, bool browse = false)
    {
        var detail = panel != DefaultFoldersPanel;
        var state = StorageScan.CheckFolder(folder);
        var exists = state == FolderState.Available;
        var head = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(new TextBlock { Text = Localizer.T(title), Style = (Style)FindResource("FolderRowTitle"),
            TextWrapping = TextWrapping.Wrap, FontSize = detail ? 13 : 14, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(info))
            head.Children.Add(new TextBlock { Text = Localizer.T(info), FontSize = 12, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Foreground = Themed("Text.Secondary"), TextWrapping = TextWrapping.Wrap });
        if (state == FolderState.Unavailable || (!exists && folder.Length > 0 && (!browse || reset != null)))
            head.Children.Add(new TextBlock { Text = Localizer.T(state == FolderState.Unavailable ? "Folder unavailable" : "Folder not found"),
                FontSize = 12, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Foreground = Themed("Status.Attention") });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        void ButtonFor(string text, string glyph, Action? action, bool enabled = true)
        {
            if (action == null) return;
            var button = new Button { Content = Localizer.T(text), Tag = glyph, Style = (Style)FindResource("CompactDockButton"),
                IsEnabled = enabled, FontSize = 12 };
            button.Click += (_, _) =>
            {
                try
                {
                    if (text == "Open folder" || CanChangeLocation()) action();
                }
                catch (Exception ex) { LocationError(ex.Message); }
            };
            actions.Children.Add(button);
        }

        ButtonFor(browse ? "Browse..." : "Add local folder", "\uE8F4", add);
        ButtonFor("Move folder", "\uE8DE", move, exists || (moveWhenMissing && state == FolderState.Missing));
        ButtonFor("Open folder", "\uE838", () =>
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }, exists);
        ButtonFor("Reset path", "\uE777", reset);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(actions, 1);
        row.Children.Add(head);
        row.Children.Add(actions);
        // Give paths the full width even when the runner has four actions.
        if (folder.Length > 0)
        {
            var path = new TextBox { Text = folder, FlowDirection = FlowDirection.LeftToRight,
                Style = (Style)FindResource("FolderPathBox"), Margin = new Thickness(0, 3, 0, 0) };
            AutomationProperties.SetName(path, Localizer.T(title));
            Grid.SetColumnSpan(path, 2);
            Grid.SetRow(path, 1);
            row.Children.Add(path);
        }
        // Long translations flow below the path instead of squeezing the label.
        void Fit()
        {
            var stack = row.ActualWidth < (detail ? 210 : 275) + actions.Children.Cast<Button>().Sum(b => b.DesiredSize.Width);
            Grid.SetColumnSpan(head, stack ? 2 : 1);
            Grid.SetColumn(actions, stack ? 0 : 1);
            Grid.SetColumnSpan(actions, stack ? 2 : 1);
            Grid.SetRow(actions, stack ? 2 : 0);
            actions.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
        row.SizeChanged += (_, _) => Fit();
        actions.SizeChanged += (_, _) => Fit();
        panel.Children.Add(new Border
        {
            Tag = panel.Tag ?? "", BorderBrush = Themed("Border.Divider"),
            BorderThickness = new Thickness(0, detail || panel.Children.Count == 0 ? 0 : 1, 0, 0),
            Padding = detail ? new Thickness(20, 2, 0, 10) : new Thickness(18, 9, 12, 11), Child = row
        });
    }

    private static string? PickFolder(string title, string current)
    {
        var dlg = new OpenFolderDialog
        {
            Title = Localizer.T(title),
            InitialDirectory = GetFolderDialogInitialDirectory(current)
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return null;
        return dlg.FolderName;
    }

    private void AddReleaseFolder(StackPanel panel, string id, string title, string folder, string exe)
    {
        var darner = id == RunnerCache.Darner;
        var pinned = _config.ReVIctoryFolderPinned;
        void Assign(string target)
        {
            if (darner) _config.NvidiaFolder = target;
            else
            {
                _config.ReVIctoryFolder = target;
                _config.ReVIctoryFolderPinned = SameFolder(target, folder) ? pinned : target.Length > 0;
            }
        }
        void Select(bool reset)
        {
            var target = reset ? "" : PickFolder("Choose the folder with your game files and exe",
                string.IsNullOrEmpty(folder) ? _config.GameFolder : folder);
            if (target == null || SameFolder(folder, target)) return;
            if (!reset) FolderMigration.Full(Path.Combine(target, exe));
            var oldTag = darner ? _config.NvidiaTag : _config.ReVIctoryTag;
            if (ApplyLocation(title, folder, target, [], () =>
            {
                SaveLocation(folder, target, path =>
                {
                    Assign(path);
                    var tag = SameFolder(path, folder) ? oldTag : "";
                    if (darner) _config.NvidiaTag = tag;
                    else _config.ReVIctoryTag = tag;
                });
            })) SyncPageRunnerStates();
        }
        AddFolderSection(panel, "Game Folder", folder, folder.Length == 0 ? null : exe, () => Select(false),
            folder.Length > 0 && File.Exists(Path.Combine(folder, exe)) ? () => MoveRunnerExe(folder, exe, Assign) : null,
            folder.Length > 0 ? () => Select(true) : null);
    }

    // These executables live alongside the game. A move must never move the game itself.
    private void MoveRunnerExe(string source, string exeName, Action<string> setFolder)
    {
        if (!CanChangeLocation()) return;
        var target = PickFolder("Choose folder", source);
        if (target == null || SameFolder(source, target)) return;
        var from = Path.Combine(source, exeName);
        var to = Path.Combine(target, exeName);
        if (!CanDeleteRunnerExe(from) || !CanDeleteRunnerExe(to)) return;
        if (ApplyLocation(exeName, source, target, [new(from, to, true)], () => SaveLocation(source, target, setFolder)))
            SyncPageRunnerStates();
    }

    private void ValidateRunnerTarget(string source, string target)
    {
        FolderMigration.Full(target);
        if (FolderMigration.Overlap(source, target) || ProtectedStoragePath(target)
            || Locations().Any(l => l.Kind != FolderKind.Runners && FolderMigration.Overlap(l.Folder, target))
            || new[] { FoxHoundRoot, RunnerService.VodkaRootDirectory, CnfOriginalFolder, CnfCommunityFolder,
                CnfAmdFolder, CnfGimzzyFolder, DarnerFolders.DefaultHome, BogdyLaunch.Home, ReVIctoryLocalFolder }
                .Any(parent => FolderMigration.Overlap(parent, target)))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
    }

    private void MoveFoxHoundFolder() => SetFoxHoundLocation(true);

    private void SetFoxHoundLocation(bool move, bool reset = false)
    {
        if (!CanChangeLocation()) return;
        var source = FoxHoundRoot;
        var standard = Path.Combine(Paths.Root, "foxhound");
        var target = reset ? standard : PickFolder("Choose the folder for FoxHound", source);
        if (target == null || SameFolder(target, source)) return;
        if (!reset) ValidateRunnerTarget(source, target);
        if (move && (ProtectedStoragePath(source) || !FoxHoundInstalled))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
        if (!reset && !move && Directory.EnumerateFileSystemEntries(target).Any() && !File.Exists(Path.Combine(target, "Foxhound.exe")))
            throw new IOException("Choose an empty folder or the folder containing Foxhound.exe.");
        var previous = _config.FoxHoundFolder;
        var tag = _config.FoxHoundTag;
        if (ApplyLocation("FoxHound", source, target, move ? [new(source, target)] : [], () =>
        {
            SaveLocation(previous, SameFolder(target, standard) ? "" : target, path =>
            {
                _config.FoxHoundFolder = path;
                _config.FoxHoundTag = move || path == previous ? tag : "";
            });
            FoxHoundFolderOverride = _config.FoxHoundFolder;
        })) UpdateFoxHoundState();
    }

    private static readonly string[] VodkaFolderParts = { "cache", "data", "mods" };

    private void AddVodkaFolder()
    {
        var folder = PickFolder("Choose the Vodka folder containing data, cache or mods", RunnerService.VodkaRootDirectory);
        if (folder == null) return;
        if (new DirectoryInfo(folder).Parent == null || !VodkaFolderParts.Any(part => Directory.Exists(Path.Combine(folder, part))))
        {
            LocationError("Choose the parent folder of Vodka's data, cache or mods folder.");
            return;
        }
        ConfirmVodkaFolder(folder);
    }

    private void ConfirmVodkaFolder(string folder) => ChangeVodkaFolder(folder, false);

    private void MoveVodkaFolder()
    {
        if (!CanChangeLocation()) return;
        var picked = PickFolder("Choose folder", RunnerService.VodkaRootDirectory);
        if (picked != null) ChangeVodkaFolder(picked, true);
    }

    private void ChangeVodkaFolder(string folder, bool move)
    {
        var current = RunnerService.VodkaRootDirectory;
        if (SameFolder(current, folder)) return;
        var standard = SameFolder(folder, RunnerService.DefaultVodkaRoot);
        if (!standard || move) ValidateRunnerTarget(current, folder);
        var separate = Locations().Any(l => l.Group == "vodka" && l.Kind == FolderKind.Cache && l.Protected);
        var parts = new List<FolderMigration.Part>();
        if (move)
        {
            foreach (var part in VodkaFolderParts)
            {
                if (part == "cache" && separate) continue;
                var source = Path.Combine(current, part);
                if (Directory.Exists(source)) parts.Add(new(source, Path.Combine(folder, part)));
            }
        }
        if (!ApplyLocation("Vodka", current, folder, parts, () =>
        {
            SaveLocation(_config.VodkaRoot, standard ? "" : folder, path => _config.VodkaRoot = path);
            RunnerService.VodkaRoot = _config.VodkaRoot;
        })) return;
        RefreshVodkaSavePage();
        RefreshModsPage();
        UpdateAutoSaveButtons();
    }
}
