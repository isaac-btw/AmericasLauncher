// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Suspect on Launch Game (single card for both Classic 3.x and Native engines).
/// Both engines install side by side under %LOCALAPPDATA%\Suspect\classic and \native, sharing \mods.
/// </summary>
public partial class MainWindow
{
    private void SuspectLog(string message) => _runnerLogs.Get(RunnerIds.Suspect).Write(message);

    private bool _suspectBusy;
    private bool _suspectRunning;
    private CancellationTokenSource? _suspectCts;
    private Action<string>? _suspectSend;
    private string _suspectStatus = "";
    private Popup? _suspectInstallMenu;

    private static bool SuspectIsNative => SuspectPackage.LoadState().Native;

    private PageRunnerActions SuspectActions() => new(
        IsInstalled: () => SuspectPackage.IsInstalled(SuspectIsNative),
        IsBusy: () => _suspectBusy,
        IsRunning: () => _suspectRunning,
        GetExecutablePath: () => SuspectPackage.ExePathFor(SuspectIsNative) ?? SuspectPackage.DirFor(SuspectIsNative),
        GetVersionTag: () =>
        {
            var native = SuspectIsNative;
            var tag = SuspectPackage.InstalledTagFor(native);
            var label = native ? "Native" : "Classic";
            return string.IsNullOrWhiteSpace(tag) ? label : $"{label} {tag}";
        },
        CheckInstalledVersionAsync: CheckSuspectChannelAsync,
        ShowStatus: _ =>
        {
            var label = SuspectIsNative ? "Native" : "Classic";
            RunnerColorLegendText.Text = string.IsNullOrWhiteSpace(_suspectStatus)
                ? $"Selected engine: Suspect {label} (switch in Install menu)."
                : _suspectStatus;
        },
        Install: ShowSuspectInstallMenu,
        CheckForUpdatesAsync: CheckSuspectAsync,
        Play: SuspectPlay_Click,
        OpenSettings: _ => ShowGameSettings(),
        Stop: SuspectStop_Click,
        ReleasesUrl: SuspectPackage.ReleasesPage)
    {
        PlayLabel = "▶  Launch Game",
        InstallToolTip = "Choose Suspect Native or Suspect Classic (3.x), then Install Stable or Select Version.",
    };

    private static async Task<UpdateStatus> CheckSuspectChannelAsync(string installedTag)
    {
        var state = SuspectPackage.LoadState();
        var native = state.Native;
        if (!SuspectPackage.IsInstalled(native)) return UpdateStatus.NotInstalled;
        var channel = native ? state.NativeChannel : state.ClassicChannel;
        var tag = native ? state.NativeTag ?? "" : state.ClassicTag ?? "";
        var releases = await SuspectPackage.GetReleasesAsync(native).WaitAsync(TimeSpan.FromSeconds(25));
        if (releases.Count == 0) return UpdateStatus.Unknown;
        if (channel == "stable" && releases.All(r => r.PreRelease)) return UpdateStatus.Unknown;
        return SuspectPackage.FindUpdate(releases, tag, channel) != null
            ? UpdateStatus.UpdateAvailable
            : UpdateStatus.UpToDate;
    }

    private async Task CheckSuspectAsync()
    {
        var state = SuspectPackage.LoadState();
        var native = state.Native;
        var label = native ? "Native" : "Classic";
        if (!SuspectPackage.IsInstalled(native))
        {
            _suspectStatus = $"Suspect {label} is not installed. Click Install.";
            SuspectLog(_suspectStatus);
            UpdatePageRunnerUi();
            return;
        }
        _suspectBusy = true;
        _suspectStatus = $"Checking Suspect {label} for updates...";
        UpdatePageRunnerUi();
        try
        {
            var tag = native ? state.NativeTag ?? "" : state.ClassicTag ?? "";
            var status = await CheckSuspectChannelAsync(tag);
            if (_runnerRegistry.FindProfile(RunnerIds.Suspect) is { } profile)
                SetPageUpdate(profile, status == UpdateStatus.UpdateAvailable);
            _suspectStatus = status switch
            {
                UpdateStatus.UpdateAvailable => $"A newer Suspect {label} release is available. Use Install to update.",
                UpdateStatus.UpToDate => $"Suspect {label} is up to date ({tag}).",
                _ => "Could not check for updates right now."
            };
            SuspectLog(_suspectStatus);
        }
        catch (Exception ex)
        {
            _suspectStatus = "Could not check for updates: " + ex.Message;
            SuspectLog(_suspectStatus);
        }
        finally
        {
            _suspectBusy = false;
            UpdatePageRunnerUi();
        }
    }

    private void ShowSuspectInstallMenu()
    {
        if (_suspectBusy || _suspectRunning) return;
        var state = SuspectPackage.LoadState();
        var native = state.Native;

        var useClassic = new Button
        {
            Content = (native ? "    " : "✓  ") + "Use Suspect Classic (3.x)",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = "Switch this card to Suspect Classic (NVIDIA only)."
        };
        var useNative = new Button
        {
            Content = (native ? "✓  " : "    ") + "Use Suspect Native",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = "Switch this card to Suspect Native (NVIDIA, AMD, Intel)."
        };
        var sep = new Separator { Margin = new Thickness(6, 4, 6, 4) };
        var stable = new Button
        {
            Content = $"Install Stable ({(native ? "Native" : "Classic 3.x")})",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = "Downloads the newest stable release for the selected engine."
        };
        var select = new Button
        {
            Content = $"Select Version ({(native ? "Native" : "Classic 3.x")})",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = "Pick any release for the selected engine."
        };

        var menu = new Popup
        {
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PlacementTarget = InstallButton,
            Child = new Border
            {
                Style = (Style)FindResource("MenuSurface"),
                Child = new StackPanel { MinWidth = 240, Children = { useClassic, useNative, sep, stable, select } },
            },
        };

        useClassic.Click += (_, _) =>
        {
            menu.IsOpen = false;
            SwitchSuspectEngine(native: false);
        };
        useNative.Click += (_, _) =>
        {
            menu.IsOpen = false;
            SwitchSuspectEngine(native: true);
        };
        stable.Click += (_, _) =>
        {
            menu.IsOpen = false;
            _ = SuspectInstallAsync(native, stable: true, pickedTag: null);
        };
        select.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            await SuspectSelectVersionAsync(native);
        };
        _suspectInstallMenu = menu;
        menu.IsOpen = true;
    }

    private void SwitchSuspectEngine(bool native)
    {
        var state = SuspectPackage.LoadState();
        if (state.Native == native) return;
        state.Native = native;
        SuspectPackage.SaveState(state);
        _suspectStatus = "";
        SuspectLog($"Switched to Suspect {(native ? "Native" : "Classic")}.");
        SyncPageRunnerStates();
        UpdatePageRunnerUi();
    }

    private async Task SuspectSelectVersionAsync(bool native)
    {
        if (_suspectBusy || _suspectRunning) return;
        List<SuspectPackage.Release> releases;
        try { releases = await SuspectPackage.GetReleasesAsync(native); }
        catch (Exception ex) { SuspectLog("ERROR: Could not load releases: " + ex.Message); return; }
        var tag = PickSuspectRelease(native, releases);
        if (tag != null) await SuspectInstallAsync(native, stable: false, pickedTag: tag);
    }

    private string? PickSuspectRelease(bool native, List<SuspectPackage.Release> releases)
    {
        if (releases.Count == 0)
        {
            SuspectLog($"No Suspect {(native ? "Native" : "Classic 3.x")} releases were found.");
            return null;
        }
        string? picked = null;
        var list = new ListBox
        {
            Height = 300,
            Margin = new Thickness(0, 0, 0, 12),
            ItemsSource = releases.Select(r => $"{r.Tag}  ({r.AssetName})" + (r.PreRelease ? "   (pre-release)" : "")).ToList(),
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
            Title = $"Select Suspect {(native ? "Native" : "Classic 3.x")} version",
            Owner = this,
            Width = 440,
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

    private async Task SuspectInstallAsync(bool native, bool stable, string? pickedTag)
    {
        var label = native ? "Native" : "Classic";
        _suspectBusy = true;
        _suspectStatus = $"Preparing Suspect {label} installation...";
        UpdatePageRunnerUi();
        try
        {
            var releases = await SuspectPackage.GetReleasesAsync(native);
            var chosen = stable
                ? SuspectPackage.LatestStable(releases) ?? throw new InvalidOperationException($"No stable Suspect {label} release was found.")
                : releases.FirstOrDefault(r => r.Tag == pickedTag) ?? throw new InvalidOperationException("No version was picked.");

            await SuspectPackage.InstallAsync(chosen, msg => Dispatcher.BeginInvoke(() =>
            {
                _suspectStatus = msg;
                SuspectLog(msg);
            }));

            var state = SuspectPackage.LoadState();
            state.Native = native;
            if (native) state.NativeChannel = stable ? "stable" : "select";
            else state.ClassicChannel = stable ? "stable" : "select";
            SuspectPackage.SaveState(state);

            _suspectStatus = $"Installed Suspect {label} {chosen.Tag}.";
            SuspectLog($"Installed Suspect {label} {chosen.Tag} ({chosen.AssetName}) in {SuspectPackage.DirFor(native)}.");
            SyncPageRunnerStates();
            RefreshLocationBars();
        }
        catch (Exception ex)
        {
            _suspectStatus = "Installation failed: " + ex.Message;
            SuspectLog("ERROR: " + _suspectStatus);
        }
        finally
        {
            _suspectBusy = false;
            UpdatePageRunnerUi();
        }
    }

    private async void SuspectPlay_Click(object sender, RoutedEventArgs e)
    {
        var native = SuspectIsNative;
        var exe = SuspectPackage.ExePathFor(native);
        if (exe == null || !File.Exists(exe) || _suspectRunning || _suspectBusy || BlockedByRunningGame()) return;
        if (!RequireGamePaths()) return;
        if (!BeginSharedPlay(BuiltInRunners.Suspect)) return;

        var gameExe = !string.IsNullOrWhiteSpace(_config.GameExe) && File.Exists(_config.GameExe)
            ? _config.GameExe
            : Path.Combine(_config.GameFolder, "game_scarlett_master.exe");
        var args = $"run \"{gameExe}\" --execute";
        var cts = new CancellationTokenSource();
        _suspectCts = cts;
        _suspectRunning = true;
        _suspectStatus = "Running...";
        UpdatePageRunnerUi();
        DiscordRpcService.SetBuild(BuiltInRunners.Suspect.Title);
        PlayTimeStart(BuiltInRunners.Suspect);
        SuspectLog($"> \"{exe}\" {args}");
        HideRunProblem();
        var diagnosis = new RunDiagnosis(gameExe);
        var source = _runnerLogs.Get(RunnerIds.Suspect);
        void SetSuspectPrompt(string text) => Dispatcher.BeginInvoke(() => RunnerConsole.SetPromptFor(source, text));
        string? lastShown = null;
        try
        {
            void Line(string line)
            {
                SuspectLog(line);
                diagnosis.Watch(line);
                lastShown = null;
                SetSuspectPrompt("");
            }
            void Partial(string text)
            {
                var plain = TerminalText.StripControlSequences(text).Trim();
                if (plain.Length == 0 || plain == lastShown) return;
                lastShown = plain;
                SetSuspectPrompt(plain);
                Dispatcher.BeginInvoke(() => RunnerConsole.FocusInputFor(RunnerIds.Suspect));
            }
            var launchEnv = _launchStore.Get(RunnerIds.Suspect)?.Env is { Count: > 0 } saved
                ? saved.ToDictionary(kv => kv.Key, kv => (string?)kv.Value, StringComparer.OrdinalIgnoreCase)
                : null;
            var code = await ProcessRunner.RunInteractiveAsync(
                exe, args, Path.GetDirectoryName(exe), Line,
                send => { _suspectSend = send; },
                cts.Token,
                environment: launchEnv,
                partial: Partial);
            SuspectLog($"{Path.GetFileName(exe)} exited with code {code}.");
            ShowRunProblem(diagnosis.Finish(code), SuspectLog);
        }
        catch (OperationCanceledException)
        {
            SuspectLog("Stopped.");
        }
        catch (Exception ex)
        {
            SuspectLog("ERROR: " + ex.Message);
        }
        finally
        {
            _suspectSend = null;
            _suspectCts = null;
            cts.Dispose();
            _suspectRunning = false;
            _suspectStatus = "";
            SetSuspectPrompt("");
            UpdatePageRunnerUi();
            DiscordRpcService.ClearBuild();
            if (PlayTimeStop(RunnerIds.Suspect) is { } played) SuspectLog(played);
        }
    }

    private void SuspectStop_Click(object sender, RoutedEventArgs e) => SuspectStop();

    private void SuspectStop() => _suspectCts?.Cancel();

    /// <summary>The "Installed in" bar: the active Suspect edition's folder, with Open only.</summary>
    private Spot SuspectSpot() => new(RunnerIds.Suspect, "Suspect",
        SuspectPackage.DirFor(SuspectIsNative),
        SuspectPackage.IsInstalled(SuspectIsNative) ? SpotState.Installed : SpotState.NotInstalled, null, null, []);
}
