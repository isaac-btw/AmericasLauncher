// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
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
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => StorageExpander.BringIntoView(new Rect(0, 0, 1, 160)));
    }

    private void FoldersRefresh_Click(object sender, RoutedEventArgs e) => RefreshFoldersPage();

    private void FolderRunnerFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FoldersPanel == null) return;
        var group = FolderRunnerFilter.SelectedValue as string;
        foreach (FrameworkElement row in FoldersPanel.Children)
            row.Visibility = string.IsNullOrEmpty(group) || group == row.Tag as string ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshFoldersPage()
    {
        if (FoldersPanel == null) return;
        var selected = FolderRunnerFilter.SelectedValue as string;
        FolderRunnerFilter.Items.Clear();
        DefaultFoldersPanel.Children.Clear();
        FoldersPanel.Children.Clear();
        var locations = Locations();
        void Group(string id, string title) =>
            FolderRunnerFilter.Items.Add(new ComboBoxItem { Tag = id, Content = Localizer.T(title) });

        void PathsFor(string group)
        {
            foreach (var entry in locations.Where(c => c.Group == group))
            {
                var move = entry.Save != null && entry.AllowMove;
                if (entry.Kind == FolderKind.Runners)
                    move = SourceProfiles.Any(p => !RunnerService.SourceFolders.ContainsKey(p.Id) && Directory.Exists(RunnerService.SourceDir(p)));
                AddFolderSection(group, entry.Kind == FolderKind.Source && group == "vodka" ? "Source and builds" : entry.Label,
                    entry.Folder, entry.Kind == FolderKind.Source && group == "vodka" ? null : entry.Note,
                    entry.Save == null ? null : () => ChangeLocation(entry, false, false),
                    move ? () => ChangeLocation(entry, true, false) : null,
                    entry.Save != null && entry.IsCustom ? () => ChangeLocation(entry, false, true) : null,
                    browse: true, detail: group != "" && entry.IsCache);
            }
        }

        Group("", "All runners");
        PathsFor("");
        foreach (var runner in new[] { CnfRunner.Community, CnfRunner.Original, CnfRunner.Amd, CnfRunner.Gimzzy })
        {
            var id = runner.ToString();
            var title = CnfDisplayName(runner);
            Group(id, title);
            var folder = CnfFolderFor(runner);
            var fixedFolder = runner == CnfRunner.Gimzzy;
            AddFolderSection(id, title, folder, CnfBuildInfo(folder),
                fixedFolder ? null : () => { ShowCnfRunner(runner); CnfCheckFolder_Click(this, new RoutedEventArgs()); },
                fixedFolder ? null : () => { ShowCnfRunner(runner); CnfMoveFolder_Click(this, new RoutedEventArgs()); },
                fixedFolder || SameFolder(folder, CnfDefaultFolderOf(runner)) ? null : () => ResetCnfFolder(runner),
                moveWhenMissing: !fixedFolder);
            PathsFor(id);
        }

        Group("vodka", "Vodka");
        AddFolderSection("vodka", "Vodka", RunnerService.VodkaRootDirectory,
            _config.RunnerCacheFolders.ContainsKey("vodka") ? "Save and Mods" : "Saves, cache and mods",
            AddVodkaFolder, MoveVodkaFolder,
            string.IsNullOrWhiteSpace(RunnerService.VodkaRoot) ? null : () => ConfirmVodkaFolder(RunnerService.DefaultVodkaRoot),
            moveWhenMissing: true);
        PathsFor("vodka");

        Group(RunnerCache.Darner, "Darner");
        AddReleaseFolder(RunnerCache.Darner, "Darner", _config.NvidiaFolder, "darner.exe");
        PathsFor(RunnerCache.Darner);
        var data = DarnerDataHome();
        var modsHome = VictoryHome();
        if (SameFolder(data, Path.Combine(modsHome, "data")))
            AddFolderSection(RunnerCache.Darner, "Darner saves and mods", modsHome, null, null, null, detail: true);
        else
        {
            AddFolderSection(RunnerCache.Darner, "Save", data ?? "", null, null, null, detail: true);
            AddFolderSection(RunnerCache.Darner, "Mods", Path.Combine(modsHome, "mods"), null, null, null, detail: true);
        }

        Group(RunnerCache.MiniXs, "MiniXS");
        AddFolderSection(RunnerCache.MiniXs, "MiniXS", MiniXsService.Dir, null,
            () => SetMiniXsLocation(false), MoveMiniXsFolder,
            string.IsNullOrWhiteSpace(MiniXsService.BaseFolder) ? null : () => SetMiniXsLocation(false, reset: true),
            moveWhenMissing: true, browse: true);
        PathsFor(RunnerCache.MiniXs);

        Group("foxhound", "FoxHound");
        AddFolderSection("foxhound", "FoxHound", FoxHoundRoot, null, () => SetFoxHoundLocation(false), MoveFoxHoundFolder,
            string.IsNullOrWhiteSpace(FoxHoundFolderOverride) ? null : () => SetFoxHoundLocation(false, reset: true));
        Group(RunnerCache.ReVIctory, "ReVIctory");
        AddReleaseFolder(RunnerCache.ReVIctory, "ReVIctory", _config.ReVIctoryFolder, "victory.exe");
        PathsFor(RunnerCache.ReVIctory);
        foreach (var source in locations.Where(l => l.Kind == FolderKind.Source && l.Group != "vodka"))
        {
            Group(source.Group, source.Label);
            PathsFor(source.Group);
        }
        FolderRunnerFilter.SelectedValue = selected ?? "";
        if (FolderRunnerFilter.SelectedIndex < 0) FolderRunnerFilter.SelectedIndex = 0;
        if (StorageExpander.IsExpanded && FoldersView.Visibility == Visibility.Visible) _ = ScanStorageAsync(locations);
    }


    /// <summary>True when the game files of a CNF runner are in the folder (the same check as Installed).</summary>
    private static bool CnfRunnerInstalled(string folder) => CnfFilesPresentIn(folder);

    /// <summary>"Build: vX.Y.Z" from the version on the first line of BUILD.txt; "Not installed" when the runner is not there.</summary>
    private static string CnfBuildInfo(string folder)
    {
        if (!CnfRunnerInstalled(folder)) return "Not installed";
        string first;
        try { first = File.ReadLines(Path.Combine(folder, "BUILD.txt")).FirstOrDefault() ?? ""; }
        catch { first = ""; }
        var m = System.Text.RegularExpressions.Regex.Match(first, @"v?\d+(?:\.\d+)+");
        return "Build: " + (m.Success ? m.Value : "unknown");
    }

    private void AddFolderSection(string group, string title, string folder, string? info,
        Action? add, Action? move, Action? reset = null, bool moveWhenMissing = false, bool browse = false, bool detail = false)
    {
        var panel = group == "" ? DefaultFoldersPanel : FoldersPanel;
        var exists = Directory.Exists(folder);
        var card = new StackPanel();
        var head = new WrapPanel();
        head.Children.Add(new TextBlock { Text = Localizer.T(title), Style = (Style)FindResource("FolderRowTitle"),
            TextWrapping = TextWrapping.Wrap, FontSize = detail ? 13 : 14, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(info))
            head.Children.Add(new TextBlock { Text = Localizer.T(info), FontSize = 12, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Foreground = Themed("Text.Secondary"), TextWrapping = TextWrapping.Wrap });
        if (!exists && folder.Length > 0 && (!browse || reset != null))
            head.Children.Add(new TextBlock { Text = Localizer.T("Folder not found"), FontSize = 12, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Foreground = Themed("Status.Attention") });
        card.Children.Add(head);
        if (folder.Length > 0)
            card.Children.Add(new TextBox { Text = folder, FlowDirection = FlowDirection.LeftToRight,
                Style = (Style)FindResource("FolderPathBox"), Margin = new Thickness(0, 4, 0, 0) });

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
        ButtonFor("Move folder", "\uE8DE", move, exists || moveWhenMissing);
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
        Grid.SetColumn(actions, 1);
        row.Children.Add(card);
        row.Children.Add(actions);
        // Long translations flow below the path instead of squeezing it into a few letters.
        void Fit()
        {
            var stack = row.ActualWidth < 300 + actions.Children.Cast<Button>().Sum(b => b.DesiredSize.Width);
            Grid.SetColumnSpan(card, stack ? 2 : 1);
            Grid.SetColumn(actions, stack ? 0 : 1);
            Grid.SetColumnSpan(actions, stack ? 2 : 1);
            Grid.SetRow(actions, stack ? 1 : 0);
            actions.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
        row.SizeChanged += (_, _) => Fit();
        actions.SizeChanged += (_, _) => Fit();
        panel.Children.Add(new Border
        {
            Tag = group, BorderBrush = Themed("Border.Divider"),
            BorderThickness = new Thickness(0, detail || panel.Children.Count == 0 ? 0 : 1, 0, 0),
            Padding = new Thickness(detail ? 36 : 18, detail ? 2 : 14, 12, 12), Child = row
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

    private void AddReleaseFolder(string id, string title, string folder, string exe)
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
        AddFolderSection(id, title, folder, folder.Length == 0 ? "Not installed" : exe, () => Select(false),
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
