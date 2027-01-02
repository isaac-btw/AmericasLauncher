// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Mandy on Launch Game. Install downloads mandy-win64.zip from its GitHub releases into %LOCALAPPDATA%\mandy, and
/// Launch Game starts leonida.exe with the Game Executable from Settings, without Mandy's own launcher.
/// </summary>
public partial class MainWindow
{
    private void MandyLog(string message) => _runnerLogs.Get(RunnerIds.Mandy).Write(message);

    private bool _mandyBusy;
    private bool _mandyRunning;
    private CancellationTokenSource? _mandyCts;
    private Action<string>? _mandySend;
    private string _mandyStatus = "";

    private PageRunnerActions MandyActions() => new(
        IsInstalled: () => MandyService.IsInstalled,
        IsBusy: () => _mandyBusy,
        IsRunning: () => _mandyRunning,
        GetExecutablePath: () => MandyService.ExePath,
        GetVersionTag: () => MandyService.LoadState().Tag ?? "",
        CheckInstalledVersionAsync: CheckMandyVersionAsync,
        ShowStatus: installed =>
        {
            RunnerColorLegendText.Text = _mandyStatus;
            MandyRuntimeButton.IsEnabled = installed && !_mandyBusy && !_mandyRunning;
        },
        Install: ShowMandyInstallMenu,
        CheckForUpdatesAsync: CheckMandyAsync,
        Play: MandyPlay_Click,
        OpenSettings: _ => OpenMandyFolder(),
        Stop: (_, _) => MandyStop(),
        ReleasesUrl: MandyService.ReleasesPage)
    {
        PlayLabel = "▶  Launch Game",
        ConsoleTip = "The first start prepares the shaders, which can take 30 minutes or more. Let it finish. In the game, F1 opens Mandy's settings.",
        InstallToolTip = "Install Stable downloads the newest stable mandy-win64.zip. Select Version lets you pick any release.",
        Uninstall = new(RunnerIds.Mandy, StorageTarget.Installation)
    };

    private static async Task<UpdateStatus> CheckMandyVersionAsync(string installedTag)
    {
        if (!MandyService.IsInstalled) return UpdateStatus.NotInstalled;
        var releases = await MandyService.GetReleasesAsync().WaitAsync(TimeSpan.FromSeconds(25));
        if (releases.Count == 0) return UpdateStatus.Unknown;
        return MandyService.FindUpdate(releases, installedTag, MandyService.LoadState().Channel) != null
            ? UpdateStatus.UpdateAvailable
            : UpdateStatus.UpToDate;
    }

    private async Task CheckMandyAsync()
    {
        if (!MandyService.IsInstalled)
        {
            ShowMandyStatus("Not installed. Click Install.");
            return;
        }
        var tag = MandyService.LoadState().Tag ?? "";
        _mandyBusy = true;
        _mandyStatus = "Checking for updates...";
        UpdatePageRunnerUi();
        try
        {
            var status = await CheckMandyVersionAsync(tag);
            if (_runnerRegistry.FindProfile(RunnerIds.Mandy) is { } profile)
                SetPageUpdate(profile, status == UpdateStatus.UpdateAvailable);
            _mandyStatus = status switch
            {
                UpdateStatus.UpdateAvailable => "A newer Mandy release is available. Use Install to update.",
                UpdateStatus.UpToDate => $"Up to date ({tag}).",
                _ => "Could not check for updates right now."
            };
        }
        catch (Exception ex)
        {
            _mandyStatus = "Could not check for updates: " + ex.Message;
        }
        finally
        {
            _mandyBusy = false;
            ShowMandyStatus(_mandyStatus);
        }
    }

    private void ShowMandyStatus(string text)
    {
        _mandyStatus = text;
        MandyLog(text);
        UpdatePageRunnerUi();
    }

    private void OpenMandyFolder()
    {
        if (MandyService.IsInstalled) OpenFolder(MandyService.Dir);
        else LocBox.Show("Install Mandy first.", BuiltInRunners.Mandy.Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowMandyInstallMenu()
    {
        if (_mandyBusy || _mandyRunning) return;
        var stable = new Button { Content = "Install Stable", Style = (Style)FindResource("MenuItemButton"), ToolTip = "The newest stable release." };
        var select = new Button { Content = "Select Version", Style = (Style)FindResource("MenuItemButton"), ToolTip = "Pick any release from the list, pre-releases included." };
        var menu = new Popup
        {
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PlacementTarget = InstallButton,
            Child = new Border
            {
                Style = (Style)FindResource("MenuSurface"),
                Child = new StackPanel { MinWidth = 220, Children = { stable, select } },
            },
        };
        stable.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            await InstallMandyAsync("stable", MandyService.LatestStable);
        };
        select.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            await InstallMandyAsync("select", PickMandyRelease);
        };
        menu.IsOpen = true;
    }

    private MandyService.Release? PickMandyRelease(List<MandyService.Release> releases)
    {
        MandyService.Release? picked = null;
        var list = new ListBox
        {
            Height = 300,
            Margin = new Thickness(0, 0, 0, 12),
            ItemsSource = releases.Select(r => r.Tag + (r.PreRelease ? "   (pre-release)" : "")).ToList(),
            SelectedIndex = 0,
        };
        var install = new Button
        {
            Content = "Install",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 6, 18, 7),
            IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var window = NewDialog("Select Mandy version", 380, 420);
        install.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            picked = releases[list.SelectedIndex];
            window.Close();
        };
        window.Content = new StackPanel { Margin = new Thickness(20), Children = { list, install } };
        window.ShowDialog();
        return picked;
    }

    private async Task InstallMandyAsync(string channel, Func<List<MandyService.Release>, MandyService.Release?> choose)
    {
        if (_mandyBusy || _mandyRunning) return;
        // Saves kept by an uninstall are still there: nothing to copy then.
        var update = MandyService.IsInstalled;
        var first = !update && !Directory.Exists(MandyService.DataDir);
        var installed = false;
        _mandyBusy = true;
        _mandyStatus = "Loading the releases...";
        UpdatePageRunnerUi();
        try
        {
            var releases = await MandyService.GetReleasesAsync();
            if (releases.Count == 0) throw new InvalidOperationException("No Mandy release with mandy-win64.zip was found.");
            if (choose(releases) is not { } release)
            {
                if (channel == "stable") throw new InvalidOperationException("No stable release was found.");
                _mandyStatus = "";
                return;
            }

            // Progress<T> brings the text back to the window's thread. The download and the unpacking run outside it.
            IProgress<string> shown = new Progress<string>(text =>
            {
                if (!_mandyBusy) return;
                _mandyStatus = text;
                UpdatePageRunnerUi();
            });
            MandyLog($"Installing {release.Tag} into {MandyService.Dir}...");
            await Task.Run(() => MandyService.InstallAsync(DownloadHttp, release, channel, shown.Report));
            MandyLog($"Installed {release.Tag}.");
            // leonida.exe is built for this Direct3D 12 and the zip leaves it out. Without it the game uses the one of
            // Windows, so a failed download does not stop the installation. An update leaves the player's choice alone.
            if (!update) await DownloadMandyRuntimesAsync(["D3D12"], shown.Report);
            _mandyStatus = update ? $"Installed {release.Tag}." : $"Installed {release.Tag}. Runtime downloads DLSS, FSR and XeSS.";
            if (_runnerRegistry.FindProfile(RunnerIds.Mandy) is { } profile) SetPageUpdate(profile, false);
            SyncPageRunnerStates();
            RefreshLocationBars();
            installed = true;
        }
        catch (Exception ex)
        {
            _mandyStatus = "Installation failed: " + ex.Message;
            MandyLog("ERROR: " + _mandyStatus);
        }
        finally
        {
            _mandyBusy = false;
            UpdatePageRunnerUi();
        }
        if (installed && first) OfferSaveCopyOnFirstInstall(BuiltInRunners.Mandy.Title, MandyService.DataDir, MandyLog);
    }

    /// <summary>Downloads runtime files beside leonida.exe. The script checks each file before it is kept.</summary>
    private async Task DownloadMandyRuntimesAsync(string[] keys, Action<string> show)
    {
        void Log(string line) => Dispatcher.BeginInvoke(() => { show(line); MandyLog(line); });
        try
        {
            var ok = keys is [DlssNeuralRendering.Key]
                ? await Task.Run(() => DlssNeuralRendering.InstallAsync(MandyService.Dir, Log, CancellationToken.None))
                : await RuntimeScript.RunAsync(MandyService.RuntimeScriptPath, MandyService.Dir, MandyService.Dir,
                    keys, Log, CancellationToken.None);
            // Also after a failure: the components before the one that failed are installed.
            MandyService.ShareFrameGeneration(MandyService.Dir);
            if (ok) Log("[ok] Downloaded and verified.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
    }

    private void MandyRuntime_Click(object sender, RoutedEventArgs e)
    {
        if (!MandyService.IsInstalled || _mandyBusy || _mandyRunning) return;
        var rows = new StackPanel();
        var note = Txt("", 12, "Text.Muted");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 12, 0, 0);
        var all = new Button { Content = "Download all", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(14, 6, 14, 7), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0), ToolTip = "Downloads every missing file that is not optional." };
        var window = NewDialog("Mandy runtime", 620, 600);
        window.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Margin = new Thickness(20), Children = { rows, all, note } },
        };

        async Task Download(string[] keys)
        {
            _mandyBusy = true;
            rows.IsEnabled = all.IsEnabled = false;
            UpdatePageRunnerUi();
            try { await DownloadMandyRuntimesAsync(keys, line => note.Text = line); }
            finally
            {
                _mandyBusy = false;
                rows.IsEnabled = true;
                Refresh();
                UpdatePageRunnerUi();
            }
        }

        void Refresh()
        {
            rows.Children.Clear();
            foreach (var runtime in MandyService.Runtimes)
            {
                var done = MandyService.HasRuntime(runtime);
                var label = Txt(runtime.Label, 13, "Text.Body");
                label.TextWrapping = TextWrapping.Wrap;
                label.VerticalAlignment = VerticalAlignment.Center;
                var status = Txt(done ? "✓ installed" : "✗ not found", 12, done ? "Status.Success" : runtime.Optional ? "Text.Muted" : "Status.Attention");
                status.VerticalAlignment = VerticalAlignment.Center;
                var button = new Button { Content = done ? "Uninstall" : "Install", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(12, 3, 12, 4), FontSize = 12, MinWidth = 84, Margin = new Thickness(12, 0, 0, 0) };
                button.Click += async (_, _) =>
                {
                    if (!done)
                    {
                        if (runtime.Key == RuntimeUninstall.MfgKey && !RuntimeUninstall.ConfirmMfgInstall(window)) return;
                        await Download([runtime.Key]);
                        return;
                    }
                    if (LocBox.Show(window, $"Uninstall {runtime.Label}?", "Uninstall runtime",
                            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                    try
                    {
                        MandyService.RemoveRuntime(MandyService.Dir, runtime);
                        note.Text = $"Removed {runtime.Label}.";
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        note.Text = $"Could not remove {runtime.Label}: {ex.Message}";
                    }
                    Refresh();
                };
                DockPanel.SetDock(button, Dock.Right);
                DockPanel.SetDock(status, Dock.Right);
                rows.Children.Add(new DockPanel { Margin = new Thickness(0, 5, 0, 5), Children = { button, status, label } });
            }
            all.IsEnabled = Missing().Length > 0;
        }

        string[] Missing() => MandyService.Runtimes.Where(r => !r.Optional && !MandyService.HasRuntime(r)).Select(r => r.Key).ToArray();

        all.Click += async (_, _) => await Download(Missing());
        Refresh();
        window.ShowDialog();
    }

    /// <summary>The NVIDIA driver's default shader heap (512 MiB) ends the game soon after the loading screen.</summary>
    private async Task CheckMandyShaderHeapAsync(CancellationToken ct)
    {
        if (await Task.Run(() => HardwareDetect.Current.Gpu.Family, ct) != HardwareDetect.GpuFamily.Nvidia) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            // 0: raised, 1: still the driver's default, 2: no answer.
            if (await ProcessRunner.RunAsync(MandyService.ExePath, "nv-profile --check", MandyService.Dir, _ => { }, limit.Token) != 1) return;
            MandyLog("[!!] The NVIDIA shader heap is at the driver's default, and the game may close after the loading screen. " +
                     $"To raise it, run this once in PowerShell as administrator: & \"{MandyService.ExePath}\" nv-profile --mb 2048");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            MandyLog("Could not read the NVIDIA shader heap: " + ex.Message);
        }
    }

    private async void MandyPlay_Click(object sender, RoutedEventArgs e)
    {
        if (!MandyService.IsInstalled || _mandyRunning || _mandyBusy || BlockedByRunningGame()) return;
        if (!RequireGamePaths() || _runnerRegistry.FindProfile(RunnerIds.Mandy) is not { } profile) return;
        if (!BeginSharedPlay(BuiltInRunners.Mandy)) return;

        var exe = MandyService.ExePath;
        var gameExe = _config.GameExe;
        var args = MandyService.PlayArguments(gameExe, seriesX: ConsoleModeFor(profile) == "x");
        var cts = new CancellationTokenSource();
        _mandyCts = cts;
        _mandyRunning = true;
        _mandyStatus = "Running...";
        UpdatePageRunnerUi();
        DiscordRpcService.SetBuild(BuiltInRunners.Mandy.Title);
        PlayTimeStart(BuiltInRunners.Mandy);
        HideRunProblem();
        var diagnosis = new RunDiagnosis(gameExe);
        try
        {
            await CheckMandyShaderHeapAsync(cts.Token);
            MandyLog($"> \"{exe}\" {args}");
            var code = await ProcessRunner.RunInteractiveAsync(
                exe, args, MandyService.Dir,
                line =>
                {
                    MandyLog(line);
                    diagnosis.Watch(line);
                },
                send => _mandySend = send,
                cts.Token,
                environment: MandyService.LaunchEnvironment(Path.GetDirectoryName(gameExe)!));
            MandyLog($"leonida.exe exited with code {code}.");
            ShowRunProblem(diagnosis.Finish(code), MandyLog);
        }
        catch (OperationCanceledException)
        {
            MandyLog("Stopped.");
        }
        catch (Exception ex)
        {
            MandyLog("ERROR: " + ex.Message);
        }
        finally
        {
            _mandySend = null;
            _mandyCts = null;
            cts.Dispose();
            _mandyRunning = false;
            _mandyStatus = "";
            UpdatePageRunnerUi();
            DiscordRpcService.ClearBuild();
            if (PlayTimeStop(RunnerIds.Mandy) is { } played) MandyLog(played);
            CommandLineGameEnded();
        }
    }

    private void MandyStop() => _mandyCts?.Cancel();

    private Spot MandySpot() => new(RunnerIds.Mandy, BuiltInRunners.Mandy.Title, MandyService.Dir,
        MandyService.IsInstalled ? SpotState.Installed : SpotState.NotInstalled, null, null, []);
}
