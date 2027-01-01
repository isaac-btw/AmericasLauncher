// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Sidebar "Runners" page: shows one card per installed runner with total disk size,
/// Cache/Pipeline size, Clear Cache/Pipeline, Uninstall Runner, and Move Runner folder to another location.
/// </summary>
public partial class MainWindow
{
    private static readonly string[] CacheFolderNames =
    [
        "cache",
        "cache-next",
        "pipelines",
        "pipeline-cache",
        "shader-cache",
        "shadercache",
        "dx_cache",
    ];

    private void RunnersPageRefresh_Click(object sender, RoutedEventArgs e) => RefreshRunnersPage();

    private void RefreshRunnersPage()
    {
        if (RunnersPageGrid == null) return;
        RunnersPageGrid.Children.Clear();

        var installed = CollectInstalledRunnersForPage();
        if (installed.Count == 0)
        {
            RunnersPageEmptyText.Visibility = Visibility.Visible;
            return;
        }
        RunnersPageEmptyText.Visibility = Visibility.Collapsed;

        foreach (var item in installed)
        {
            var card = BuildRunnersPageCard(item);
            RunnersPageGrid.Children.Add(card);
        }
    }

    private sealed record RunnerPageItem(
        string Id,
        string Name,
        string Folder,
        List<string> CacheDirs,
        Action? MoveAction,
        List<string>? DeleteFiles = null,
        List<string>? DeleteDirs = null);

    private List<RunnerPageItem> CollectInstalledRunnersForPage()
    {
        var list = new List<RunnerPageItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string id, string name, string? folder, List<string>? extraCaches = null, Action? moveAction = null,
            List<string>? deleteFiles = null, List<string>? deleteDirs = null)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            var full = Path.GetFullPath(folder);
            if (!seen.Add(id + "|" + full)) return;

            var caches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sub in CacheFolderNames)
            {
                var p = Path.Combine(full, sub);
                if (Directory.Exists(p)) caches.Add(p);
            }
            if (extraCaches != null)
                foreach (var c in extraCaches)
                    if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c))
                        caches.Add(Path.GetFullPath(c));

            list.Add(new RunnerPageItem(id, name, full, caches.ToList(), moveAction, deleteFiles, deleteDirs));
        }

        foreach (var t in ViseTargets())
        {
            if (t.Runner.Id is RunnerIds.Suspect or RunnerIds.Bogdy) continue;
            if (!ViseRunnerInstalled(t) || ViseRunnerDir(t) is not { } exeDir) continue;
            var id = t.Runner.Id;
            var folder = exeDir;
            // For CNF/LMB runners whose exe lives in bin\, the runner root is the parent folder.
            if (id is RunnerIds.CnfCommunity or RunnerIds.CnfAmd or RunnerIds.CnfGimzzy
                && Path.GetFileName(exeDir).Equals("bin", StringComparison.OrdinalIgnoreCase)
                && Path.GetDirectoryName(exeDir) is { } parent)
                folder = parent;
            if (id == RunnerIds.Lmb) folder = LmbService.Root;

            Action? move = id switch
            {
                RunnerIds.VodkaContinued => MoveVodkaContinuedFolder,
                RunnerIds.Lmb => MoveLmbFolder,
                RunnerIds.Tequila => MoveTequilaFolder,
                RunnerIds.CnfCommunity => () =>
                {
                    if (TryOpenCnfCard(CnfRunner.Community))
                        CnfMoveFolder_Click(this, new RoutedEventArgs());
                },
                _ => null,
            };

            List<string>? extraCaches = id switch
            {
                RunnerIds.Tequila => [TequilaService.CacheDir],
                RunnerIds.Bogdy when BogdyPackage.IsDeluxeInstalled() => [BogdyPackage.DeluxeCacheRoot],
                _ => null,
            };
            if (id == RunnerIds.Darner)
            {
                var darnerLocal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "darner");
                var darnerExe = !string.IsNullOrWhiteSpace(DarnerExe) && File.Exists(DarnerExe)
                    ? DarnerExe
                    : Path.Combine(DarnerInstallFolder, "darner.exe");
                var darnerCaches = new List<string> { Path.Combine(darnerLocal, "cache-next") };
                Add(id, t.Runner.Title, darnerLocal, darnerCaches, move,
                    deleteFiles: [darnerExe],
                    deleteDirs: [darnerLocal]);
            }
            else
            {
                Add(id, t.Runner.Title, folder, extraCaches, move);
            }
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (SuspectPackage.IsInstalled(false))
            Add(RunnerIds.Suspect, "Suspect Classic", SuspectPackage.DirFor(false),
                [Path.Combine(local, "suspect-classic", "cache")]);
        if (SuspectPackage.IsInstalled(true))
            Add(RunnerIds.Suspect, "Suspect Native", SuspectPackage.DirFor(true),
                [Path.Combine(local, "suspect-native", "cache-next"), Path.Combine(local, "suspect-native", "cache")]);
        if (CoroqService.IsInstalled)
            Add(RunnerIds.Coroq, BuiltInRunners.Coroq.Title, CoroqService.Dir);
        if (WingVInService.IsInstalled)
            Add(RunnerIds.WingVIn, BuiltInRunners.WingVIn.Title, WingVInService.Dir, [WingVInService.CacheDir]);
        if (MandyService.IsInstalled)
            Add(RunnerIds.Mandy, BuiltInRunners.Mandy.Title, MandyService.Dir, [MandyService.CacheDir]);
        if (File.Exists(BogdyPackage.ExePathFor(nvidia: false)))
            Add(RunnerIds.Bogdy, "VIctory - Bogdy (AMD)", BogdyPackage.Root,
                BogdyPackage.IsDeluxeInstalled() ? [BogdyPackage.DeluxeCacheRoot] : null);
        if (File.Exists(BogdyPackage.ExePathFor(nvidia: true)))
            Add(RunnerIds.Bogdy, "VIctory - Bogdy (NVIDIA)", BogdyPackage.NvidiaRoot,
                BogdyPackage.IsNvidiaNative() ? [BogdyPackage.NvidiaNativeCacheRoot] : null);

        return list;
    }

    private Border BuildRunnersPageCard(RunnerPageItem item)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

        var openBtn = new Button
        {
            Content = "Open folder",
            Style = (Style)FindResource("CompactSecondaryButton"),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = item.Folder,
        };
        openBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.Folder}\"") { UseShellExecute = true }); }
            catch { }
        };
        DockPanel.SetDock(openBtn, Dock.Right);
        header.Children.Add(openBtn);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Get("Text.Heading"),
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = item.Folder,
            FontSize = 11,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 310,
            Margin = new Thickness(0, 2, 0, 0),
        });
        header.Children.Add(titleStack);

        var totalVal = new TextBlock { Text = "Calculating...", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ThemeBrushes.Get("Text.Heading"), HorizontalAlignment = HorizontalAlignment.Right };
        var cacheVal = new TextBlock { Text = "Calculating...", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ThemeBrushes.Get("Text.Body"), HorizontalAlignment = HorizontalAlignment.Right };

        Grid StatRow(string label, TextBlock valueTb)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Secondary") });
            Grid.SetColumn(valueTb, 1);
            g.Children.Add(valueTb);
            return g;
        }

        var statsBox = new Border
        {
            Background = ThemeBrushes.Get("Surface.Inset"),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 12),
            Child = new StackPanel
            {
                Children =
                {
                    StatRow("Total runner size", totalVal),
                    StatRow("Cache / Pipeline size", cacheVal),
                },
            },
        };

        var clearCacheBtn = new Button
        {
            Content = "Clear Cache/Pipeline",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 8),
            IsEnabled = item.CacheDirs.Count > 0,
        };
        var uninstallBtn = new Button
        {
            Content = "Uninstall Runner",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 8),
            Foreground = ThemeBrushes.Get("Status.DangerMuted"),
        };

        Button moveBtn;
        if (item.MoveAction != null)
        {
            moveBtn = new Button
            {
                Content = "Move Runner folder to another location",
                Style = (Style)FindResource("SecondaryButton"),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 0, 8),
            };
            var action = item.MoveAction;
            moveBtn.Click += (_, _) =>
            {
                action();
                RefreshRunnersPage();
            };
        }
        else
        {
            var moveContent = new StackPanel { Orientation = Orientation.Horizontal };
            moveContent.Children.Add(new TextBlock { Text = "Move Runner folder to another location", VerticalAlignment = VerticalAlignment.Center });
            moveContent.Children.Add(new TextBlock
            {
                Text = "Soon",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrushes.Get("Text.Muted"),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            moveBtn = new Button
            {
                Content = moveContent,
                Style = (Style)FindResource("SecondaryButton"),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 0, 8),
                IsEnabled = false,
            };
        }

        clearCacheBtn.Click += async (_, _) =>
        {
            if (item.CacheDirs.Count == 0) return;
            var listText = string.Join("\n", item.CacheDirs);
            if (LocBox.Show($"Delete the cache / pipeline folder(s) for {item.Name}?\n\n{listText}",
                    "Clear Cache/Pipeline", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            clearCacheBtn.IsEnabled = false;
            var errs = new List<string>();
            await Task.Run(() =>
            {
                foreach (var dir in item.CacheDirs)
                {
                    try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errs.Add($"{dir}: {ex.Message}"); }
                }
            });
            if (errs.Count > 0)
                LocBox.Show("Some cache files could not be removed:\n\n" + string.Join("\n", errs),
                    "Clear Cache/Pipeline", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshRunnersPage();
        };

        uninstallBtn.Click += async (_, _) =>
        {
            if (BlockedByRunningGame()) return;
            bool selective = item.DeleteFiles != null || item.DeleteDirs != null;
            if (selective)
            {
                var targets = (item.DeleteFiles ?? []).Where(File.Exists)
                    .Concat((item.DeleteDirs ?? []).Where(Directory.Exists))
                    .ToList();
                if (targets.Count == 0)
                {
                    RefreshRunnersPage();
                    return;
                }
                if (LocBox.Show($"Uninstall {item.Name}?\n\nThis will delete only:\n" + string.Join("\n", targets),
                        "Uninstall Runner", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
                uninstallBtn.IsEnabled = clearCacheBtn.IsEnabled = false;
                try
                {
                    await Task.Run(() =>
                    {
                        foreach (var file in item.DeleteFiles ?? [])
                            if (File.Exists(file)) File.Delete(file);
                        foreach (var dir in item.DeleteDirs ?? [])
                            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                    });
                    if (item.Id == RunnerIds.Darner) UpdateDarnerState();
                    SyncPageRunnerStates();
                    RefreshLocationBars();
                    RefreshRunnerCards();
                    RefreshRunnersPage();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LocBox.Show($"Could not uninstall {item.Name}: {ex.Message}",
                        "Uninstall Runner", MessageBoxButton.OK, MessageBoxImage.Warning);
                    uninstallBtn.IsEnabled = true;
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(_config.GameFolder)
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.Folder)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(_config.GameFolder)),
                    StringComparison.OrdinalIgnoreCase))
            {
                LocBox.Show($"Refusing to delete {item.Folder} because it is your Game Folder.",
                    "Uninstall Runner", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (LocBox.Show($"Uninstall {item.Name}?\n\nThis will delete the entire folder:\n{item.Folder}",
                    "Uninstall Runner", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            uninstallBtn.IsEnabled = clearCacheBtn.IsEnabled = false;
            try
            {
                await Task.Run(() =>
                {
                    if (Directory.Exists(item.Folder))
                        Directory.Delete(item.Folder, recursive: true);
                });
                SyncPageRunnerStates();
                RefreshLocationBars();
                RefreshRunnerCards();
                RefreshRunnersPage();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LocBox.Show($"Could not uninstall {item.Name}: {ex.Message}",
                    "Uninstall Runner", MessageBoxButton.OK, MessageBoxImage.Warning);
                uninstallBtn.IsEnabled = true;
            }
        };

        var actions = new WrapPanel();
        actions.Children.Add(clearCacheBtn);
        actions.Children.Add(uninstallBtn);
        actions.Children.Add(moveBtn);

        _ = Task.Run(() =>
        {
            long totalBytes = 0;
            if (item.DeleteFiles != null || item.DeleteDirs != null)
            {
                foreach (var file in item.DeleteFiles ?? [])
                    if (File.Exists(file))
                        try { totalBytes += new FileInfo(file).Length; } catch { }
                foreach (var dir in item.DeleteDirs ?? [])
                    totalBytes += ComputeDirectoryBytes(dir);
            }
            else
            {
                totalBytes = ComputeDirectoryBytes(item.Folder);
            }
            long cacheBytes = 0;
            foreach (var c in item.CacheDirs) cacheBytes += ComputeDirectoryBytes(c);
            Dispatcher.BeginInvoke(() =>
            {
                totalVal.Text = FormatBytes(totalBytes);
                cacheVal.Text = item.CacheDirs.Count == 0 ? "None" : FormatBytes(cacheBytes);
            });
        });

        return new Border
        {
            Background = ThemeBrushes.Get("Surface.Field"),
            BorderBrush = ThemeBrushes.Get("Border.Card"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 15, 18, 11),
            Margin = new Thickness(0, 0, 14, 14),
            Width = 460,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Children = { header, statsBox, actions } },
        };
    }

    private static long ComputeDirectoryBytes(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }))
            {
                try { total += new FileInfo(file).Length; }
                catch { }
            }
        }
        catch { }
        return total;
    }
}
