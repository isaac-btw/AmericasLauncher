// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// WingVIn on Launch Game (AMD GPUs). Install downloads WingVIn-windows-x64.zip from
/// git.gtahub.st/wingvindev/WingVIn/releases into %LOCALAPPDATA%\wingvin.
/// Launch Game starts WingVIn.exe run --game &lt;gameFolder&gt; directly without opening WingVIn's own launcher UI.
/// </summary>
public partial class MainWindow
{
    private void WingVInLog(string message) => _runnerLogs.Get(RunnerIds.WingVIn).Write(message);

    private bool _wingVinBusy;
    private bool _wingVinRunning;
    private CancellationTokenSource? _wingVinCts;
    private Action<string>? _wingVinSend;
    private string _wingVinStatus = "";
    private Popup? _wingVinInstallMenu;

    private PageRunnerActions WingVInActions() => new(
        IsInstalled: () => WingVInService.IsInstalled,
        IsBusy: () => _wingVinBusy,
        IsRunning: () => _wingVinRunning,
        GetExecutablePath: () => WingVInService.ExePath,
        GetVersionTag: () => WingVInService.LoadState().Tag ?? "",
        CheckInstalledVersionAsync: CheckWingVInChannelAsync,
        ShowStatus: _ => RunnerColorLegendText.Text = _wingVinStatus,
        Install: ShowWingVInInstallMenu,
        CheckForUpdatesAsync: CheckWingVInAsync,
        Play: WingVInPlay_Click,
        OpenSettings: _ => WingVInGameSettings_Click(this, new RoutedEventArgs()),
        Stop: WingVInStop_Click,
        ReleasesUrl: WingVInService.ReleasesPage)
    {
        PlayLabel = "▶  Launch Game",
        ConsoleTip = "AMD GPUs only (RDNA 2, 3 or 4 with Resizable BAR / SAM enabled). Saves and mods live inside WingVIn's folder.",
        InstallToolTip = "Install Stable downloads the newest stable WingVIn-windows-x64.zip. Select Version lets you pick any release.",
        Uninstall = new(RunnerIds.WingVIn, StorageTarget.Installation)
    };

    private static async Task<UpdateStatus> CheckWingVInChannelAsync(string installedTag)
    {
        if (!WingVInService.IsInstalled) return UpdateStatus.NotInstalled;
        var channel = WingVInService.LoadState().Channel;
        var releases = await WingVInService.GetReleasesAsync().WaitAsync(TimeSpan.FromSeconds(25));
        if (releases.Count == 0) return UpdateStatus.Unknown;
        if (channel == "stable" && releases.All(r => r.PreRelease)) return UpdateStatus.Unknown;
        return WingVInService.FindUpdate(releases, installedTag, channel) != null
            ? UpdateStatus.UpdateAvailable
            : UpdateStatus.UpToDate;
    }

    private async Task CheckWingVInAsync()
    {
        if (!WingVInService.IsInstalled)
        {
            _wingVinStatus = "Not installed. Click Install.";
            WingVInLog(_wingVinStatus);
            UpdatePageRunnerUi();
            return;
        }
        var state = WingVInService.LoadState();
        _wingVinBusy = true;
        _wingVinStatus = "Checking for updates...";
        UpdatePageRunnerUi();
        try
        {
            var status = await CheckWingVInChannelAsync(state.Tag ?? "");
            if (_runnerRegistry.FindProfile(RunnerIds.WingVIn) is { } profile)
                SetPageUpdate(profile, status == UpdateStatus.UpdateAvailable);
            _wingVinStatus = status switch
            {
                UpdateStatus.UpdateAvailable => "A newer WingVIn release is available. Use Install to update.",
                UpdateStatus.UpToDate => $"Up to date ({state.Tag}).",
                _ => "Could not check for updates right now."
            };
            WingVInLog(_wingVinStatus);
        }
        catch (Exception ex)
        {
            _wingVinStatus = "Could not check for updates: " + ex.Message;
            WingVInLog(_wingVinStatus);
        }
        finally
        {
            _wingVinBusy = false;
            UpdatePageRunnerUi();
        }
    }

    private void OpenWingVInConfig()
    {
        if (!WingVInService.IsInstalled)
        {
            LocBox.Show("Install WingVIn first.", BuiltInRunners.WingVIn.Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ResolveWingVInGameFolder() is { } folder)
            try { WingVInService.WriteGameDir(folder); } catch { }
        if (!File.Exists(WingVInService.ConfigPath))
        {
            OpenFolder(WingVInService.Dir);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WingVInService.ConfigPath)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            WingVInLog("Could not open config.toml: " + ex.Message);
        }
    }

    private void ShowWingVInInstallMenu()
    {
        if (_wingVinBusy || _wingVinRunning) return;
        var stable = new Button { Content = "Install Stable", Style = (Style)FindResource("MenuItemButton"), ToolTip = "The newest stable release." };
        var select = new Button { Content = "Select Version", Style = (Style)FindResource("MenuItemButton"), ToolTip = "Pick any release from the list, pre-releases included." };
        var menu = new Popup
        {
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Style = (Style)FindResource("MenuSurface"),
                Child = new StackPanel { MinWidth = 220, Children = { stable, select } },
            },
        };
        stable.Click += (_, _) =>
        {
            menu.IsOpen = false;
            _ = WingVInInstallAsync(stable: true, pickedTag: null);
        };
        select.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            await WingVInSelectVersionAsync();
        };
        _wingVinInstallMenu = menu;
        OpenInstallMenu(menu, InstallButton);
    }

    private async Task WingVInSelectVersionAsync()
    {
        if (_wingVinBusy || _wingVinRunning) return;
        List<WingVInService.Release> releases;
        try { releases = await WingVInService.GetReleasesAsync(); }
        catch (Exception ex) { WingVInLog("ERROR: Could not load releases: " + ex.Message); return; }
        var tag = PickWingVInRelease(releases);
        if (tag != null) await WingVInInstallAsync(stable: false, pickedTag: tag);
    }

    private string? PickWingVInRelease(List<WingVInService.Release> releases)
    {
        if (releases.Count == 0)
        {
            WingVInLog("No WingVIn releases with WingVIn-windows-x64.zip were found.");
            return null;
        }
        string? picked = null;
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
        var window = new Window
        {
            Title = "Select WingVIn version",
            Owner = this,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ThemeBrushes.Get("Surface.Card"),
        };
        ThemeService.ApplyWindowTheme(window);
        install.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            picked = releases[list.SelectedIndex].Tag;
            window.Close();
        };
        window.Content = new StackPanel { Margin = new Thickness(20), Children = { list, install } };
        window.ShowDialog();
        return picked;
    }

    private async Task WingVInInstallAsync(bool stable, string? pickedTag)
    {
        bool first = WingVInService.LoadState().Tag == null;
        bool installed = false;
        _wingVinBusy = true;
        _wingVinStatus = "Preparing WingVIn installation...";
        UpdatePageRunnerUi();
        try
        {
            var releases = await WingVInService.GetReleasesAsync();
            var chosen = stable
                ? WingVInService.LatestStable(releases) ?? throw new InvalidOperationException("No stable release was found.")
                : releases.FirstOrDefault(r => r.Tag == pickedTag) ?? throw new InvalidOperationException("No version was picked.");

            await WingVInService.InstallAsync(chosen, msg => Dispatcher.BeginInvoke(() =>
            {
                _wingVinStatus = msg;
                WingVInLog(msg);
            }));

            var state = WingVInService.LoadState();
            state.Channel = stable ? "stable" : "select";
            WingVInService.SaveState(state);
            if (ResolveWingVInGameFolder() is { } gameFolder)
            {
                try { WingVInService.WriteGameDir(gameFolder); } catch { }
            }
            _wingVinStatus = $"Installed {chosen.Tag}.";
            WingVInLog($"Installed {chosen.Tag} ({(stable ? "Install Stable" : "Select Version")}) in {WingVInService.Dir}.");
            SyncPageRunnerStates();
            RefreshLocationBars();
            installed = true;
        }
        catch (Exception ex)
        {
            _wingVinStatus = "Installation failed: " + ex.Message;
            WingVInLog("ERROR: " + _wingVinStatus);
        }
        finally
        {
            _wingVinBusy = false;
            UpdatePageRunnerUi();
        }
        if (installed && first)
        {
            WingVInGameSettings_Click(this, new RoutedEventArgs());
            OfferSaveCopyOnFirstInstall(BuiltInRunners.WingVIn.Title, WingVInService.SavesDir, WingVInLog);
        }
    }

    private string? ResolveWingVInGameFolder()
    {
        if (!string.IsNullOrWhiteSpace(_config.GameExe) && File.Exists(_config.GameExe))
        {
            var dir = Path.GetDirectoryName(_config.GameExe);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) return dir;
        }
        if (!string.IsNullOrWhiteSpace(_config.GameFolder) && Directory.Exists(_config.GameFolder))
            return _config.GameFolder;
        return null;
    }

    private async void WingVInPlay_Click(object sender, RoutedEventArgs e)
    {
        if (!WingVInService.IsInstalled || _wingVinRunning || _wingVinBusy || BlockedByRunningGame()) return;
        var gameFolder = ResolveWingVInGameFolder();
        if (gameFolder == null)
        {
            LocBox.Show("Set your Game Folder / Game Executable in Settings first.", BuiltInRunners.WingVIn.Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!BeginSharedPlay(BuiltInRunners.WingVIn)) return;

        try { WingVInService.WriteGameDir(gameFolder); }
        catch (Exception ex) { WingVInLog("Could not update config.toml: " + ex.Message); }

        var exe = WingVInService.ExePath;
        var args = $"run --game \"{gameFolder.TrimEnd('\\', '/')}\"";
        var cts = new CancellationTokenSource();
        _wingVinCts = cts;
        _wingVinRunning = true;
        _wingVinStatus = "Running...";
        UpdatePageRunnerUi();
        DiscordRpcService.SetBuild(BuiltInRunners.WingVIn.Title);
        PlayTimeStart(BuiltInRunners.WingVIn);
        WingVInLog($"> \"{exe}\" {args}");
        if (Environment.IsPrivilegedProcess)
            WingVInLog("[!!] Americas Launcher is running as Administrator. WingVIn's graphics driver may hang or refuse to load when elevated — restart the launcher without Administrator rights.");
        HideRunProblem();
        var gameExe = Path.Combine(gameFolder, "game_scarlett_master.exe");
        var diagnosis = new RunDiagnosis(File.Exists(gameExe) ? gameExe : _config.GameExe);
        var source = _runnerLogs.Get(RunnerIds.WingVIn);
        void SetWingVInPrompt(string text) => Dispatcher.BeginInvoke(() => RunnerConsole.SetPromptFor(source, text));
        string? lastShown = null;
        var driverCheckFailed = false;
        try
        {
            void Line(string line)
            {
                WingVInLog(line);
                diagnosis.Watch(line);
                if (line.Contains("PengVIn's driver does not run here", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("graphics driver didn't load", StringComparison.OrdinalIgnoreCase))
                    driverCheckFailed = true;
                lastShown = null;
                SetWingVInPrompt("");
            }
            void Partial(string text)
            {
                var plain = TerminalText.StripControlSequences(text).Trim();
                if (plain.Length == 0 || plain == lastShown) return;
                lastShown = plain;
                SetWingVInPrompt(plain);
                Dispatcher.BeginInvoke(() => RunnerConsole.FocusInputFor(RunnerIds.WingVIn));
            }
            var code = await ProcessRunner.RunInteractiveAsync(
                exe, args, WingVInService.Dir, Line,
                send => { _wingVinSend = send; },
                cts.Token,
                partial: Partial);
            WingVInLog($"WingVIn.exe exited with code {code}.");
            var problem = driverCheckFailed || code == 11
                ? new RunProblem(
                    "WingVIn's graphics driver did not load (exit code 11).",
                    "WingVIn's driver self-check (win-check --card) timed out or was refused. " +
                    "1) Close Americas Launcher and start it WITHOUT Administrator rights. " +
                    "2) Close overlay/capture apps (Overwolf, Medal, RTSS/Afterburner, OBS, Steam/Epic/GOG overlays). " +
                    "3) Make sure you have an AMD RX 6000+ (RDNA 2/3/4) GPU with a recent Adrenalin driver and Resizable BAR (SAM) enabled in BIOS. " +
                    "4) Check %LOCALAPPDATA%\\wingvin\\logs\\driver-check.txt for details.")
                : diagnosis.Finish(code);
            ShowRunProblem(problem, WingVInLog);
        }
        catch (OperationCanceledException)
        {
            WingVInLog("Stopped.");
        }
        catch (Exception ex)
        {
            WingVInLog("ERROR: " + ex.Message);
        }
        finally
        {
            _wingVinSend = null;
            _wingVinCts = null;
            cts.Dispose();
            _wingVinRunning = false;
            _wingVinStatus = "";
            SetWingVInPrompt("");
            UpdatePageRunnerUi();
            DiscordRpcService.ClearBuild();
            if (PlayTimeStop(RunnerIds.WingVIn) is { } played) WingVInLog(played);
        }
    }

    private void WingVInStop_Click(object sender, RoutedEventArgs e) => WingVInStop();

    private void WingVInStop() => _wingVinCts?.Cancel();

    private Spot WingVInSpot() => new(RunnerIds.WingVIn, BuiltInRunners.WingVIn.Title, WingVInService.Dir,
        WingVInService.IsInstalled ? SpotState.Installed : SpotState.NotInstalled, null, null, []);

    private void WarnWingVInModSupport(Window? owner = null, string title = "WingVIn Mod Support")
    {
        const string msg = "WingVIn mod support is not tested yet and may not work for all mods. Developers are actively improving it through updates.";
        if (owner != null) LocBox.Show(owner, msg, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else LocBox.Show(msg, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
