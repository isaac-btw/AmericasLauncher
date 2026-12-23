// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

using AmericasLauncher.Models;

namespace AmericasLauncher;

/// <summary>
/// Auto Save: the save zips of the saves folder in the GitHub repository. Install puts a chosen save into the saves
/// folder of Darner and/or the Victory based runners (data\TITLE_ID\saves). The first Install keeps the current saves
/// folder as saves.old. Re-Save moves the current saves to saves.replaced and restores saves.old.
/// </summary>
public partial class MainWindow
{
    // Read a committed manifest from raw.githubusercontent.com instead of listing the directory through
    // api.github.com. The Contents API has a low unauthenticated rate limit shared by launcher users.
    // Keep saves/index.json in sync whenever a ZIP is added or removed from saves/.
    private const string AutoSaveIndexUrl = "https://raw.githubusercontent.com/isaac-btw/AmericasLauncher/main/saves/index.json";
    private const string AutoSaveRawBaseUrl = "https://raw.githubusercontent.com/isaac-btw/AmericasLauncher/main/saves/";
    // Install offers individual runners. Export and Re-Save can also open the
    // common VIctory folder, which has no runner profile of its own.
    private static readonly BuiltInRunner[] AutoSaveRunners =
    [
        BuiltInRunners.Darner, BuiltInRunners.Vodka, BuiltInRunners.VodkaRdna,
        BuiltInRunners.VodkaContinued, BuiltInRunners.Tequila, BuiltInRunners.Coroq, BuiltInRunners.WingVIn,
        BuiltInRunners.Suspect, BuiltInRunners.ReVictory, BuiltInRunners.MiniXs,
        BuiltInRunners.CnfOriginal, BuiltInRunners.CnfCommunity, BuiltInRunners.CnfAmd,
        BuiltInRunners.CnfGimzzy, BuiltInRunners.Bogdy, BuiltInRunners.Lmb
    ];

    private static readonly string[] AutoSaveSourceIds =
    [
        RunnerIds.Darner, SaveSourceIds.VictoryBased, RunnerIds.Vodka, RunnerIds.VodkaRdna, RunnerIds.VodkaContinued,
        RunnerIds.Tequila, RunnerIds.Coroq, RunnerIds.WingVIn, RunnerIds.Suspect, RunnerIds.ReVictory, RunnerIds.MiniXs,
        RunnerIds.Lmb, RunnerIds.Bogdy, RunnerIds.CnfOriginal, RunnerIds.CnfCommunity,
        RunnerIds.CnfAmd, RunnerIds.CnfGimzzy
    ];

    // Keep the names used in exported filenames and in the restore dialog.
    private string SaveSourceLabel(string sourceId) => sourceId switch
    {
        RunnerIds.Vodka => VodkaSaveLabel,
        SaveSourceIds.VictoryBased => "VIctory",
        RunnerIds.CnfOriginal => "CNF",
        RunnerIds.CnfCommunity => "Community CNF-Larp",
        _ => BuiltInRunners.TitleFor(sourceId)
    };

    private const string AutoSaveBackupName = "saves.old";
    /// <summary>Install and Re-Save move the saves folder they replace to saves.replaced, so nothing is deleted at once.</summary>
    private const string AutoSaveReplacedSuffix = ".replaced";

    /// <summary>One row of the list: the save, and the runners it is installed in.</summary>
    public sealed record AutoSaveItem(string Name, string Url, string InstalledOn)
    {
        internal LocalSaveArchive? Archive { get; } = LocalSaveArchive.Inspect(LocalSavesRoot, Url);
    }

    private bool _autoSaveBusy;
    private List<(string Name, string Url)> _autoSaveSaves = new();

    /// <summary>The saves folder of a runner (its newest data\TITLE_ID\saves), or null when the game has not made one yet.</summary>
    private string? AutoSaveSavesFolder(string sourceId, bool forWrite = false)
    {
        static string? ResolveData(string dataDir, bool forWrite)
        {
            if (FindSavesFolderIn(dataDir) is { } found) return found;
            if (forWrite && !string.IsNullOrWhiteSpace(dataDir))
            {
                var target = Path.Combine(dataDir, "7952987A", "saves");
                Directory.CreateDirectory(target);
                return target;
            }
            return null;
        }

        if (sourceId == RunnerIds.Suspect)
        {
            if (!SuspectIsNative) return ResolveData(SuspectClassicDataDir(), forWrite);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var altData = Path.Combine(local, "suspect-native", "data");
            var pkgData = Path.Combine(SuspectPackage.NativeDir, "data");
            if (FindSavesFolderIn(altData) is { } altSaves) return altSaves;
            if (FindSavesFolderIn(pkgData) is { } pkgSaves) return pkgSaves;
            return forWrite ? ResolveData(altData, forWrite: true) : null;
        }

        return sourceId switch
        {
            RunnerIds.Darner => FindSavesFolder(),
            RunnerIds.Vodka => VodkaSavesFolder(forWrite),
            RunnerIds.VodkaContinued => ResolveData(Path.Combine(RunnerService.VodkaContinuedRoot, "data"), forWrite),
            RunnerIds.Tequila => ResolveData(TequilaService.DataDir, forWrite),
            RunnerIds.Coroq => ResolveData(Path.Combine(CoroqService.Dir, "data"), forWrite),
            RunnerIds.WingVIn => ResolveData(WingVInService.SavesDir, forWrite),
            RunnerIds.ReVictory => ResolveData(Path.Combine(ReVictoryInstallFolder, "data"), forWrite),
            RunnerIds.MiniXs => ResolveData(Path.Combine(MiniXsService.Dir, "data"), forWrite),
            RunnerIds.Bogdy => ResolveData(BogdyPackage.DataRootFor(RunnerService.BogdyNvidia), forWrite),
            RunnerIds.CnfOriginal => FindSavesFolderIn(Path.Combine(CnfOriginalFolder, "data")),
            RunnerIds.CnfCommunity => FindSavesFolderIn(Path.Combine(CnfCommunityFolder, "data")),
            RunnerIds.CnfGimzzy => FindSavesFolderIn(Path.Combine(GimzzyDataRoot, "data")),
            RunnerIds.CnfAmd => FindSavesFolderIn(Path.Combine(CnfAmdFolder, "data")),
            SaveSourceIds.VictoryBased => FindSavesFolderIn(Path.Combine(VictoryBasedHome(), "data")),
            _ => RunnerSaveSources().FirstOrDefault(s => s.SaveSourceId == sourceId)?.Saves
        };
    }

    private bool IsAutoSaveRunnerInstalled(string id) => id switch
    {
        RunnerIds.Darner => DarnerInstalled,
        RunnerIds.Vodka => RuntimeVodkaProfile() is { } v && RunnerInstalled(v),
        RunnerIds.VodkaRdna => RuntimeVodkaRdnaProfile() is { } vr && RunnerInstalled(vr),
        RunnerIds.VodkaContinued => RuntimeVodkaContinuedProfile() is { } vc && RunnerInstalled(vc),
        RunnerIds.Tequila => TequilaService.IsInstalled,
        RunnerIds.Coroq => CoroqService.IsInstalled,
        RunnerIds.WingVIn => WingVInService.IsInstalled,
        RunnerIds.Suspect => SuspectPackage.IsInstalled(false) || SuspectPackage.IsInstalled(true),
        RunnerIds.ReVictory => !string.IsNullOrWhiteSpace(ReVictoryInstallFolder) && File.Exists(Path.Combine(ReVictoryInstallFolder, "victory.exe")),
        RunnerIds.MiniXs => !string.IsNullOrWhiteSpace(MiniXsService.Exe) && File.Exists(MiniXsService.Exe),
        RunnerIds.Bogdy => File.Exists(BogdyPackage.ExePathFor(RunnerService.BogdyNvidia)),
        RunnerIds.Lmb => LmbService.IsInstalled,
        RunnerIds.CnfOriginal => File.Exists(Path.Combine(CnfOriginalFolder, "bin", "larp.exe")),
        RunnerIds.CnfCommunity => File.Exists(Path.Combine(CnfCommunityFolder, "bin", "larp.exe")),
        RunnerIds.CnfAmd => File.Exists(Path.Combine(CnfAmdFolder, "bin", "larp.exe")),
        RunnerIds.CnfGimzzy => File.Exists(Path.Combine(CnfGimzzyFolder, "bin", "larp.exe")),
        _ => false,
    };

    private static string AutoSaveBackupPath(string saves) =>
        Path.Combine(Path.GetDirectoryName(saves)!, AutoSaveBackupName);

    /// <summary>True when a runner's saves.old backup exists, so Re-Save has something to bring back.</summary>
    private bool AutoSaveHasBackup()
    {
        var isShared = _sharedSaves.Protection();
        foreach (var sourceId in AutoSaveSourceIds)
        {
            var saves = AutoSaveSavesFolder(sourceId, forWrite: true);
            if (saves != null && Directory.Exists(AutoSaveBackupPath(saves)) && !isShared(saves)) return true;
        }
        return false;
    }

    /// <summary>Install is off while busy; Re-Save is off while busy or until a saves.old backup exists.</summary>
    private void UpdateAutoSaveButtons()
    {
        if (AutoSaveInstallButton == null) return;
        AutoSaveInstallButton.IsEnabled = !_autoSaveBusy;
        AutoSaveReSaveButton.IsEnabled = !_autoSaveBusy && AutoSaveHasBackup();
        AutoSaveDeleteButton.IsEnabled = !_autoSaveBusy
            && AutoSaveListBox.SelectedItem is AutoSaveItem selected && IsLocalSave(selected);
    }

    private void AutoSaveListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateAutoSaveButtons();

    /// <summary>
    /// Builds the raw download URL with the file name percent-encoded, including literal '%' characters
    /// in names such as "%100 Story.zip".
    /// </summary>
    internal static string BuildAutoSaveDownloadUrl(string fileName, string downloadUrl)
    {
        var queryIndex = downloadUrl.IndexOf('?');
        var pathPart = queryIndex >= 0 ? downloadUrl[..queryIndex] : downloadUrl;
        var queryPart = queryIndex >= 0 ? downloadUrl[queryIndex..] : "";
        var slashIndex = pathPart.LastIndexOf('/');
        if (slashIndex < 0) return downloadUrl;
        return pathPart[..(slashIndex + 1)] + Uri.EscapeDataString(fileName) + queryPart;
    }

    private int _saveListRequest;

    /// <summary>Local exports are available even while GitHub is slow or unreachable.</summary>
    private async Task RefreshAutoSaveListAsync()
    {
        if (AutoSaveListBox == null || _autoSaveBusy) return;
        var request = ++_saveListRequest;
        var loading = Localizer.T("Loading saves...");
        AutoSaveInfoText.Text = loading;
        RebuildAutoSaveList();
        try
        {
            using var resp = await ApiHttp.GetAsync(AutoSaveIndexUrl);
            resp.EnsureSuccessStatusCode();
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (request != _saveListRequest) return;
            var list = new List<(string Name, string Url)>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                var file = entry.GetString() ?? "";
                if (file.Length <= 4 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || !file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !names.Add(file)) continue;
                list.Add((Path.GetFileNameWithoutExtension(file), BuildAutoSaveDownloadUrl(file, AutoSaveRawBaseUrl)));
            }
            _autoSaveSaves = list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            // A transfer rebuilds the list itself. Don't overwrite its selection or result.
            if (_autoSaveBusy) return;
            RebuildAutoSaveList();
            if (AutoSaveInfoText.Text == loading)
                AutoSaveInfoText.Text = AutoSaveListBox.Items.Count == 0 ? "No saves in the list yet." : "";
        }
        catch (Exception ex)
        {
            if (request != _saveListRequest || _autoSaveBusy || AutoSaveInfoText.Text != loading) return;
            AutoSaveInfoText.Text = "Could not load the saves list: " + ex.Message
                + (_autoSaveSaves.Count > 0 ? " The last loaded list is still shown." : "");
        }
    }

    private void RebuildAutoSaveList()
    {
        if (AutoSaveListBox == null) return;
        var selected = AutoSaveListBox.SelectedItem as AutoSaveItem;
        var installed = _config.AutoSaveInstalled;
        var namedVodka = TryNamedVodkaTarget(RuntimeVodkaProfile(), out var named);
        var vodkaKey = namedVodka && named == null ? null : AutoSaveTargetKey(RunnerIds.Vodka, named?.Saves);
        AutoSaveListBox.ItemsSource = _autoSaveSaves.Concat(LocalSaveItems()).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(save =>
        {
            var runners = AutoSaveRunners
                .Where(r => (r.Id == RunnerIds.Vodka ? vodkaKey : r.Id) is { } key
                    && installed.GetValueOrDefault(key) == save.Name)
                .Select(r => SaveSourceLabel(r.Id)).ToList();
            return new AutoSaveItem(save.Name, save.Url, runners.Count == 0 ? "" : "   Installed: " + string.Join(", ", runners));
        }).ToList();
        FilterSaves();
        if (selected != null)
            AutoSaveListBox.SelectedItem = AutoSaveListBox.Items.Cast<AutoSaveItem>()
                .FirstOrDefault(item => item.Url == selected.Url);
        UpdateAutoSaveButtons();
    }

    private bool CanModifyAutoSaves(string title)
    {
        if (!SaveRestoreBlockedByGameOrBusy()) return true;
        LocBox.Show("Close any running game and wait for save or folder operations to finish first.", title,
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private async void AutoSaveInstall_Click(object sender, RoutedEventArgs e)
    {
        if (!CanModifyAutoSaves("Auto Save")) return;
        if (AutoSaveListBox.SelectedItem is not AutoSaveItem save)
        {
            LocBox.Show("Choose a save in the list first.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var installedRunners = AutoSaveRunners.Where(r => IsAutoSaveRunnerInstalled(r.Id)).ToList();
        if (installedRunners.Count == 0)
        {
            LocBox.Show("No runners are installed yet. Install a runner first.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var namedSelected = TryNamedVodkaTarget(RuntimeVodkaProfile(), out var named);
        var vodkaDestination = AutoSaveSavesFolder(RunnerIds.Vodka, forWrite: true);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var choices = installedRunners.Select(runner => (Runner: runner, Box: new CheckBox
        {
            Content = SaveSourceLabel(runner.Id),
            IsChecked = runner.Id == RunnerIds.Darner && !namedSelected || runner.Id == RunnerIds.Vodka && named != null && vodkaDestination != null,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 13,
            Foreground = ThemeBrushes.Get("Text.Primary")
        })).ToList();
        var win = NewDialog("Install save", 460, 620);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (choices.All(c => c.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var listPanel = new StackPanel();
        foreach (var c in choices) listPanel.Children.Add(c.Box);
        var header = Txt("Install \"" + save.Name + "\" into:", 14, "Text.Heading");
        win.Content = DialogLayout([header, new ScrollViewer { Content = listPanel, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }], ok, cancel);
        win.ShowDialog();
        if (!picked) return;

        var destinations = choices.Where(c => c.Box.IsChecked == true)
            .Select(c => (c.Runner, Saves: c.Runner.Id == RunnerIds.Vodka ? vodkaDestination : AutoSaveSavesFolder(c.Runner.Id, forWrite: true),
                Redirected: IsRedirectedSaveTarget(c.Runner.Id))).ToList();
        var isShared = _sharedSaves.Protection();
        if (destinations.Any(t => t.Runner.Id == RunnerIds.Vodka
            && !string.Equals(t.Saves, VodkaSavesFolder(forWrite: true), StringComparison.OrdinalIgnoreCase)))
        {
            LocBox.Show("The selected saves folder changed. Choose the destination again.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (destinations.Any(t => t.Saves is { } path && isShared(path)))
        {
            LocBox.Show("Auto Save cannot replace a shared saves folder.", "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (destinations.All(target => target.Saves == null))
        {
            LocBox.Show("No verified saves folder is available for the selected runners.", "Auto Save",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!CanModifyAutoSaves("Auto Save")) return;
        _autoSaveBusy = true;
        UpdateAutoSaveButtons();
        var zipPath = Path.Combine(Path.GetTempPath(), $"AmericasLauncher-save-{Guid.NewGuid():N}.zip");
        var done = new List<string>();
        try
        {
            AutoSaveInfoText.Text = "Installing " + save.Name + "...";
            if (save.Url.StartsWith(LocalSaveUrlPrefix, StringComparison.OrdinalIgnoreCase))
            {
                await LocalSaveArchive.CopyToAsync(LocalSavesRoot, save.Url, save.Archive, zipPath);
            }
            else
            {
                using var resp = await DownloadHttp.GetAsync(save.Url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                await using var file = File.Create(zipPath);
                await resp.Content.CopyToAsync(file);
            }
            if (_playRuns.Count > 0 || LauncherBusyExcludingSaveOps || _saveBackupBusy)
            {
                LocBox.Show("Install cancelled because a game, backup, or folder operation started while downloading.",
                    "Auto Save", MessageBoxButton.OK, MessageBoxImage.Information);
                AutoSaveInfoText.Text = "Install cancelled.";
                return;
            }
            var disappeared = new List<string>();
            foreach (var (runner, saves, redirected) in destinations)
            {
                bool Confirmed() => ConfirmSaveTarget(runner.Id, saves, redirected);
                if (!Confirmed() || saves == null || isShared(saves))
                {
                    disappeared.Add(runner.Title);
                    continue;
                }
                var backup = AutoSaveBackupPath(saves);
                await Task.Run(() =>
                {
                    using var mutation = _sharedSaves.BeginPrivateMutation();
                    if (!Dispatcher.Invoke(Confirmed)) throw new IOException("The selected saves folder changed.");
                    mutation.VerifyTarget(saves);
                    mutation.VerifyTarget(backup);
                    if (!Directory.Exists(backup))
                    {
                        if (redirected) FolderTransfer.Measure(saves);
                        CopyAutoSaveBackup(saves, backup);
                    }
                    ReplaceSavesFolder(mutation, zipPath, saves, () => Dispatcher.Invoke(Confirmed));
                });
                _saveBackupSeen.TryRemove(saves, out _);
                _config.AutoSaveInstalled[AutoSaveTargetKey(runner.Id, saves)] = save.Name;
                done.Add(SaveSourceLabel(runner.Id));
            }
            if (disappeared.Count > 0)
                LocBox.Show("Skipped " + string.Join(", ", disappeared) + " because its saves folder is no longer available.",
                    "Auto Save", MessageBoxButton.OK, MessageBoxImage.Warning);
            AutoSaveInfoText.Text = done.Count > 0
                ? "Installed " + save.Name + " into " + string.Join(", ", done) + "."
                : "No saves were installed.";
        }
        catch (Exception ex)
        {
            LocBox.Show("Install failed: " + Localizer.T(ex.Message), "Auto Save", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { File.Delete(zipPath); } catch { /* the temp file is removed by Windows later */ }
            if (done.Count > 0) _configService.Save(_config);
            _autoSaveBusy = false;
            UpdateAutoSaveButtons();
            RebuildAutoSaveList();
        }
    }

    /// <summary>Asks which runner's saves to bring back. Returns the chosen source IDs, or null when cancelled.</summary>
    private List<string>? PickReSaveTargets(List<string> sourceIds)
    {
        List<string>? result = null;
        var win = NewDialog("Re-Save", 420, 340);
        win.SizeToContent = SizeToContent.Height;
        var stack = new StackPanel();
        void Add(string text, List<string> chosen)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += (_, _) => { result = chosen; win.Close(); };
            stack.Children.Add(button);
        }
        foreach (var id in sourceIds) Add(SaveSourceLabel(id), [id]);
        if (sourceIds.Count > 1) Add("All (" + string.Join(", ", sourceIds.Select(SaveSourceLabel)) + ")", sourceIds);
        var close = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Which runner's saves do you want to bring back?", 14, "Text.Heading"), stack }, close);
        win.ShowDialog();
        return result;
    }

    private static string AutoSaveTargetKey(string label, string? saves)
    {
        var home = saves == null ? null : SharedSaves.NamedProfileHome(SaveProfileRoot, saves);
        return home == null ? label : label + ":" + Path.GetFileName(home);
    }

    private bool IsRedirectedSaveTarget(string sourceId) => sourceId == RunnerIds.Vodka &&
        RedirectedVodkaRoot(RuntimeVodkaProfile()) != null;

    private bool ConfirmSaveTarget(string sourceId, string? saves, bool redirected, bool useNamed = true) => saves != null
        && redirected == IsRedirectedSaveTarget(sourceId)
        && string.Equals(saves, sourceId == RunnerIds.Vodka ? VodkaSavesFolder(forWrite: true, useNamed: useNamed) : AutoSaveSavesFolder(sourceId, forWrite: true), StringComparison.OrdinalIgnoreCase);

    private async void AutoSaveReSave_Click(object sender, RoutedEventArgs e)
    {
        if (!CanModifyAutoSaves("Re-Save")) return;
        if (!AutoSaveHasBackup()) { UpdateAutoSaveButtons(); return; }
        var backups = new List<(string SourceId, string Saves, string Backup, bool Redirected)>();
        var isShared = _sharedSaves.Protection();
        foreach (var sourceId in AutoSaveSourceIds)
        {
            var saves = AutoSaveSavesFolder(sourceId, forWrite: true);
            if (saves == null || isShared(saves)) continue;
            var backup = AutoSaveBackupPath(saves);
            var redirected = IsRedirectedSaveTarget(sourceId);
            if (Directory.Exists(backup) && (!redirected || VodkaDefaultSaves.CanWrite(backup, directory: true)))
                backups.Add((sourceId, saves, backup, redirected));
        }
        if (backups.Count == 0)
        {
            LocBox.Show("There is no saves.old backup to bring back yet. A backup is made the first time you press Install.",
                "Re-Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (backups.Count > 1)
        {
            var picked = PickReSaveTargets(backups.Select(b => b.SourceId).ToList());
            if (picked == null) return;
            backups = backups.Where(b => picked.Contains(b.SourceId)).ToList();
        }
        var names = string.Join(", ", backups.Select(b => SaveSourceLabel(b.SourceId)));
        // The backup is made once, at the first Install: say how old it is, so newer saves are not replaced by surprise.
        var oldest = backups.Min(b => Directory.GetLastWriteTime(b.Backup));
        if (LocBox.Show(Localizer.T($"Restore the original saves for {names}?")
                + "\n" + Localizer.T($"The oldest backup is from {oldest:g}.")
                + "\n\n" + Localizer.T("Your current saves will be kept in a replacement recovery folder."),
                "Re-Save", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes
            || !CanModifyAutoSaves("Re-Save"))
            return;

        _autoSaveBusy = true;
        UpdateAutoSaveButtons();
        var done = new List<string>();
        try
        {
            foreach (var b in backups)
            {
                bool Confirmed() => ConfirmSaveTarget(b.SourceId, b.Saves, b.Redirected)
                    && (!b.Redirected || VodkaDefaultSaves.CanWrite(b.Backup, directory: true));
                await Task.Run(() =>
                {
                    using var mutation = _sharedSaves.BeginPrivateMutation();
                    if (!Dispatcher.Invoke(Confirmed)) throw new IOException("The selected saves folder changed.");
                    mutation.VerifyTarget(b.Backup);
                    if (b.Redirected && !VodkaDefaultSaves.CanPromoteBackup(b.Backup))
                        throw new IOException("Cannot use the selected Vodka save backup.");
                    if (!Dispatcher.Invoke(Confirmed)) throw new IOException("The selected saves folder changed.");
                    mutation.Replace(b.Backup, b.Saves, AutoSaveReplacedSuffix);
                });
                _saveBackupSeen.TryRemove(b.Saves, out _);
                _config.AutoSaveInstalled.Remove(AutoSaveTargetKey(b.SourceId, b.Saves));
                done.Add(SaveSourceLabel(b.SourceId));
            }
            AutoSaveInfoText.Text = "Re-Saved: " + string.Join(", ", done) + ".";
        }
        catch (Exception ex)
        {
            LocBox.Show("Re-Save failed: " + ex.Message, "Re-Save", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (done.Count > 0) _configService.Save(_config);
            _autoSaveBusy = false;
            UpdateAutoSaveButtons();
            RebuildAutoSaveList();
        }
    }

    /// <summary>Copies the saves folder to saves.old. Written under a temporary name first, so a half copy is never taken for a backup.</summary>
    private static void CopyAutoSaveBackup(string saves, string backup)
    {
        var temp = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(temp);
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(saves, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(temp, Path.GetRelativePath(saves, dir)));
            foreach (var file in Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(temp, Path.GetRelativePath(saves, file)), true);
            Directory.Move(temp, backup);
        }
        catch
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>
    /// Extracts the "saves" folder of the zip and puts it in place of the given saves folder. The zip is unpacked
    /// beside it first, so a broken zip leaves the current saves folder as it was.
    /// </summary>
    private static void ReplaceSavesFolder(SharedSaves.PrivateMutation mutation, string zipPath, string saves, Func<bool> confirmed) =>
        mutation.ReplaceFromZip(zipPath, saves, AutoSaveReplacedSuffix, confirmed);
}
