// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Separate Launch Game cards for Suspect (Native) and Suspect Classic (Other runners).
/// Both engines install side by side under %LOCALAPPDATA%\Suspect\native and \classic, sharing \mods.
/// </summary>
public partial class MainWindow
{
    private void SuspectLog(string message) => _runnerLogs.Get(RunnerIds.Suspect).Write(message);
    private void SuspectClassicLog(string message) => _runnerLogs.Get(RunnerIds.SuspectClassic).Write(message);

    private bool _suspectBusy, _suspectClassicBusy;
    private bool _suspectRunning, _suspectClassicRunning;
    private CancellationTokenSource? _suspectCts, _suspectClassicCts;
    private Action<string>? _suspectSend, _suspectClassicSend;
    private string _suspectStatus = "", _suspectClassicStatus = "";
    private Popup? _suspectInstallMenu;

    private static bool SuspectIsNative => true;

    private PageRunnerActions SuspectActions() => BuildSuspectActions(native: true);
    private PageRunnerActions SuspectClassicActions() => BuildSuspectActions(native: false);

    private PageRunnerActions BuildSuspectActions(bool native)
    {
        var label = native ? "Native" : "Classic";
        var id = native ? RunnerIds.Suspect : RunnerIds.SuspectClassic;
        return new PageRunnerActions(
            IsInstalled: () => SuspectPackage.IsInstalled(native),
            IsBusy: () => native ? _suspectBusy : _suspectClassicBusy,
            IsRunning: () => native ? _suspectRunning : _suspectClassicRunning,
            GetExecutablePath: () => SuspectPackage.ExePathFor(native) ?? SuspectPackage.DirFor(native),
            GetVersionTag: () =>
            {
                var tag = SuspectPackage.InstalledTagFor(native);
                return string.IsNullOrWhiteSpace(tag) ? label : $"{label} {tag}";
            },
            CheckInstalledVersionAsync: _ => CheckSuspectChannelAsync(native),
            ShowStatus: _ =>
            {
                var cur = native ? _suspectStatus : _suspectClassicStatus;
                RunnerColorLegendText.Text = string.IsNullOrWhiteSpace(cur)
                    ? (native
                        ? "Suspect Native (NVIDIA, AMD, Intel)."
                        : "Suspect Classic (3.x, NVIDIA only).")
                    : cur;
            },
            Install: () => ShowSuspectInstallMenu(native),
            CheckForUpdatesAsync: () => CheckSuspectAsync(native),
            Play: (s, e) => SuspectPlay_Click(native),
            OpenSettings: _ => ShowSuspectGameSettings(native),
            Stop: (s, e) => SuspectStop(native),
            ReleasesUrl: SuspectPackage.ReleasesPage)
        {
            PlayLabel = "▶  Launch Game",
            InstallToolTip = $"Install Stable or Select Version for Suspect {label}.",
        };
    }

    private static async Task<UpdateStatus> CheckSuspectChannelAsync(bool native)
    {
        var state = SuspectPackage.LoadState();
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

    private async Task CheckSuspectAsync(bool native)
    {
        var label = native ? "Native" : "Classic";
        var id = native ? RunnerIds.Suspect : RunnerIds.SuspectClassic;
        void Log(string m) { if (native) SuspectLog(m); else SuspectClassicLog(m); }
        void SetStatus(string m) { if (native) _suspectStatus = m; else _suspectClassicStatus = m; }
        void SetBusy(bool b) { if (native) _suspectBusy = b; else _suspectClassicBusy = b; }

        if (!SuspectPackage.IsInstalled(native))
        {
            var msg = $"Suspect {label} is not installed. Click Install.";
            SetStatus(msg);
            Log(msg);
            UpdatePageRunnerUi();
            return;
        }
        SetBusy(true);
        SetStatus($"Checking Suspect {label} for updates...");
        UpdatePageRunnerUi();
        try
        {
            var state = SuspectPackage.LoadState();
            var tag = native ? state.NativeTag ?? "" : state.ClassicTag ?? "";
            var status = await CheckSuspectChannelAsync(native);
            if (_runnerRegistry.FindProfile(id) is { } profile)
                SetPageUpdate(profile, status == UpdateStatus.UpdateAvailable);
            var text = status switch
            {
                UpdateStatus.UpdateAvailable => $"A newer Suspect {label} release is available. Use Install to update.",
                UpdateStatus.UpToDate => $"Suspect {label} is up to date ({tag}).",
                _ => "Could not check for updates right now."
            };
            SetStatus(text);
            Log(text);
        }
        catch (Exception ex)
        {
            var err = "Could not check for updates: " + ex.Message;
            SetStatus(err);
            Log(err);
        }
        finally
        {
            SetBusy(false);
            UpdatePageRunnerUi();
        }
    }

    private void ShowSuspectInstallMenu(bool native)
    {
        if (native ? (_suspectBusy || _suspectRunning) : (_suspectClassicBusy || _suspectClassicRunning)) return;
        var label = native ? "Native" : "Classic 3.x";

        var stable = new Button
        {
            Content = $"Install Stable ({label})",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = $"Downloads the newest stable Suspect {label} release."
        };
        var select = new Button
        {
            Content = $"Select Version ({label})",
            Style = (Style)FindResource("MenuItemButton"),
            ToolTip = $"Pick any Suspect {label} release."
        };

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
            _ = SuspectInstallAsync(native, stable: true, pickedTag: null);
        };
        select.Click += async (_, _) =>
        {
            menu.IsOpen = false;
            await SuspectSelectVersionAsync(native);
        };
        _suspectInstallMenu = menu;
        OpenInstallMenu(menu, InstallButton);
    }

    private async Task SuspectSelectVersionAsync(bool native)
    {
        if (native ? (_suspectBusy || _suspectRunning) : (_suspectClassicBusy || _suspectClassicRunning)) return;
        List<SuspectPackage.Release> releases;
        try { releases = await SuspectPackage.GetReleasesAsync(native); }
        catch (Exception ex)
        {
            if (native) SuspectLog("ERROR: Could not load releases: " + ex.Message);
            else SuspectClassicLog("ERROR: Could not load releases: " + ex.Message);
            return;
        }
        var tag = PickSuspectRelease(native, releases);
        if (tag != null) await SuspectInstallAsync(native, stable: false, pickedTag: tag);
    }

    private string? PickSuspectRelease(bool native, List<SuspectPackage.Release> releases)
    {
        if (releases.Count == 0)
        {
            var msg = $"No Suspect {(native ? "Native" : "Classic 3.x")} releases were found.";
            if (native) SuspectLog(msg); else SuspectClassicLog(msg);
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
        var id = native ? RunnerIds.Suspect : RunnerIds.SuspectClassic;
        var label = native ? "Native" : "Classic";
        void Log(string m) { if (native) SuspectLog(m); else SuspectClassicLog(m); }
        void SetStatus(string m) { if (native) _suspectStatus = m; else _suspectClassicStatus = m; }
        void SetBusy(bool b) { if (native) _suspectBusy = b; else _suspectClassicBusy = b; }

        if (!SuspectPackage.IsInstalled(native) && !ConfirmFirstInstallLocation(id)) return;
        SetBusy(true);
        var wasInstalled = SuspectPackage.IsInstalled(native);
        SetStatus($"Preparing Suspect {label} installation...");
        UpdatePageRunnerUi();
        try
        {
            var releases = await SuspectPackage.GetReleasesAsync(native);
            var chosen = stable
                ? SuspectPackage.LatestStable(releases) ?? throw new InvalidOperationException($"No stable Suspect {label} release was found.")
                : releases.FirstOrDefault(r => r.Tag == pickedTag) ?? throw new InvalidOperationException("No version was picked.");

            await SuspectPackage.InstallAsync(chosen, msg => Dispatcher.BeginInvoke(() =>
            {
                SetStatus(msg);
                Log(msg);
            }));

            var state = SuspectPackage.LoadState();
            if (native) state.NativeChannel = stable ? "stable" : "select";
            else state.ClassicChannel = stable ? "stable" : "select";
            SuspectPackage.SaveState(state);

            SetStatus($"Installed Suspect {label} {chosen.Tag}.");
            Log($"Installed Suspect {label} {chosen.Tag} ({chosen.AssetName}) in {SuspectPackage.DirFor(native)}.");
            SyncPageRunnerStates();
            RefreshLocationBars();
            if (!wasInstalled && _runnerRegistry.FindProfile(id) is { } suspectProfile)
            {
                Opened(native ? "runtime:suspect" : "runtime:suspect-classic");
                UpdateRuntimeNotice(suspectProfile);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    ShowVodkaRuntimeDialog(suspectProfile);
                    ShowSuspectGameSettings(native);
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var dataDir = native ? Path.Combine(local, "suspect-native", "data") : SuspectClassicDataDir();
                    OfferSaveCopyOnFirstInstall($"Suspect {label}", dataDir, Log);
                });
            }
        }
        catch (Exception ex)
        {
            var err = "Installation failed: " + ex.Message;
            SetStatus(err);
            Log("ERROR: " + err);
        }
        finally
        {
            SetBusy(false);
            UpdatePageRunnerUi();
        }
    }

    private async void SuspectPlay_Click(bool native)
    {
        var id = native ? RunnerIds.Suspect : RunnerIds.SuspectClassic;
        var builtIn = native ? BuiltInRunners.Suspect : BuiltInRunners.SuspectClassic;
        void Log(string m) { if (native) SuspectLog(m); else SuspectClassicLog(m); }
        void SetStatus(string m) { if (native) _suspectStatus = m; else _suspectClassicStatus = m; }

        var exe = SuspectPackage.ExePathFor(native);
        var isRunning = native ? _suspectRunning : _suspectClassicRunning;
        var isBusy = native ? _suspectBusy : _suspectClassicBusy;
        if (exe == null || !File.Exists(exe) || isRunning || isBusy || BlockedByRunningGame()) return;
        if (!RequireGamePaths()) return;
        if (!BeginSharedPlay(builtIn)) return;

        var gameExe = !string.IsNullOrWhiteSpace(_config.GameExe) && File.Exists(_config.GameExe)
            ? _config.GameExe
            : Path.Combine(_config.GameFolder, "game_scarlett_master.exe");
        var args = native ? $"run \"{gameExe}\"" : $"run \"{gameExe}\" --execute";
        var cts = new CancellationTokenSource();
        if (native) { _suspectCts = cts; _suspectRunning = true; }
        else { _suspectClassicCts = cts; _suspectClassicRunning = true; }
        SetStatus("Running...");
        UpdatePageRunnerUi();
        DiscordRpcService.SetBuild(builtIn.Title);
        PlayTimeStart(builtIn);
        Log($"> \"{exe}\" {args}");
        HideRunProblem();
        var diagnosis = new RunDiagnosis(gameExe);
        var source = _runnerLogs.Get(id);
        void SetSuspectPrompt(string text) => Dispatcher.BeginInvoke(() => RunnerConsole.SetPromptFor(source, text));
        string? lastShown = null;
        try
        {
            void Line(string line)
            {
                Log(line);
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
                _ = Dispatcher.BeginInvoke(() => RunnerConsole.FocusInputFor(id));
            }
            var launchOptions = _launchStore.Get(id) ?? _launchStore.Get(RunnerIds.Suspect);
            var envDict = launchOptions?.Env is { Count: > 0 } saved
                ? saved.ToDictionary(kv => kv.Key, kv => (string?)kv.Value, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            // Suspect Native only: point DLSS, Streamline, and MFG Unlocker to AmericasLauncher's
            // own folders (Suspect\native\...) when present, falling back to Suspect Native's
            // downloaded SDK folder (%LOCALAPPDATA%\suspect-native\nvidia-sdk\Streamline\bin\x64).
            if (native)
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var suspectHome = Path.Combine(localAppData, "suspect-native");
                var nativeDir = SuspectPackage.DirFor(true);
                var sdkX64 = Path.Combine(suspectHome, "nvidia-sdk", "Streamline", "bin", "x64");

                // Match the official Suspect launcher (DKSus17/Suspect native.rs): pass core SUSPECT_NATIVE_* env vars
                // so Suspect-Native-3.3.1.exe finds home, game folder, cache, and mods reliably on every PC.
                Directory.CreateDirectory(suspectHome);
                var gameFolderTxt = Path.Combine(suspectHome, "game-folder.txt");
                if (!File.Exists(gameFolderTxt) && !string.IsNullOrWhiteSpace(_config.GameFolder))
                {
                    try { File.WriteAllText(gameFolderTxt, _config.GameFolder); } catch { }
                }

                void SetIfMissing(string key, string value)
                {
                    if (!envDict.TryGetValue(key, out var cur) || string.IsNullOrWhiteSpace(cur))
                        envDict[key] = value;
                }

                SetIfMissing("SUSPECT_NATIVE_HOME", suspectHome);
                if (!string.IsNullOrWhiteSpace(_config.GameFolder))
                    SetIfMissing("SUSPECT_NATIVE_GAME_DIR", _config.GameFolder);
                SetIfMissing("SUSPECT_NATIVE_CACHE_DIR", Path.Combine(suspectHome, "cache-next"));
                SetIfMissing("SUSPECT_NATIVE_MODS_DIR", SuspectPackage.ModsDir);
                SetIfMissing("SUSPECT_NATIVE_UPDATE_CHECK", "0");
                SetIfMissing("SUSPECT_NATIVE_PRELOAD_WINDOW", "1");

                if (!envDict.TryGetValue("SUSPECT_NATIVE_DLSS_PATH", out var existingDlss) || string.IsNullOrWhiteSpace(existingDlss))
                {
                    var launcherDlss = Path.Combine(nativeDir, "dlss");
                    if (File.Exists(Path.Combine(launcherDlss, "nvngx_dlss.dll")))
                    {
                        envDict["SUSPECT_NATIVE_DLSS_PATH"] = launcherDlss;
                        Log($"DLSS path: {launcherDlss}");
                    }
                    else if (File.Exists(Path.Combine(sdkX64, "nvngx_dlss.dll")))
                    {
                        envDict["SUSPECT_NATIVE_DLSS_PATH"] = sdkX64;
                        Log($"DLSS path (SDK fallback): {sdkX64}");
                    }
                }

                if (!envDict.TryGetValue("SUSPECT_NATIVE_STREAMLINE_DIR", out var existingSl) || string.IsNullOrWhiteSpace(existingSl))
                {
                    var launcherSl = Path.Combine(nativeDir, "streamline");
                    if (File.Exists(Path.Combine(launcherSl, "sl.interposer.dll")))
                    {
                        envDict["SUSPECT_NATIVE_STREAMLINE_DIR"] = launcherSl;
                        Log($"Streamline path: {launcherSl}");
                    }
                    else if (File.Exists(Path.Combine(sdkX64, "sl.interposer.dll")))
                    {
                        envDict["SUSPECT_NATIVE_STREAMLINE_DIR"] = sdkX64;
                        Log($"Streamline path (SDK fallback): {sdkX64}");
                    }
                }

                if (!envDict.TryGetValue("SUSPECT_NATIVE_MFG_UNLOCKER_DLL", out var existingMfg) || string.IsNullOrWhiteSpace(existingMfg))
                {
                    var mfgDll = Path.Combine(nativeDir, "mfg", "MFGUnlocker.dll");
                    if (File.Exists(mfgDll))
                    {
                        envDict["SUSPECT_NATIVE_MFG_UNLOCKER_DLL"] = mfgDll;
                        Log($"MFG Unlocker path: {mfgDll}");
                    }
                }

                // Auto-enable openNR route when the RTX 20/30/40 openNR build is installed beside suspect-native.exe.
                // Also migrate dlss-nr-compat\nvngx_dlssnr.dll from Suspect\native\ if it was installed before first launch.
                var innerDir = Path.Combine(nativeDir, "native");
                var rootOpenNr = Path.Combine(nativeDir, "dlss-nr-compat", "nvngx_dlssnr.dll");
                var innerOpenNr = Path.Combine(innerDir, "dlss-nr-compat", "nvngx_dlssnr.dll");
                if (Directory.Exists(innerDir) && !File.Exists(innerOpenNr) && File.Exists(rootOpenNr))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(innerOpenNr)!);
                        File.Copy(rootOpenNr, innerOpenNr, overwrite: true);
                        Log($"Copied openNR DLSS 5 model into {innerOpenNr}");
                    }
                    catch { }
                }
                if (!envDict.TryGetValue("SUSPECT_DLSS_NR_ROUTE", out var existingNrRoute) || string.IsNullOrWhiteSpace(existingNrRoute))
                {
                    if (File.Exists(innerOpenNr))
                    {
                        envDict["SUSPECT_DLSS_NR_ROUTE"] = "opennr";
                        Log("DLSS 5 Neural Rendering route: opennr (auto-detected dlss-nr-compat\\nvngx_dlssnr.dll)");
                    }
                }
            }

            var launchEnv = envDict.Count > 0 ? envDict : null;
            var fullArgs = string.IsNullOrWhiteSpace(launchOptions?.ExtraArgs) ? args : $"{args} {launchOptions.ExtraArgs.Trim()}";
            var code = await ProcessRunner.RunInteractiveAsync(
                exe, fullArgs, Path.GetDirectoryName(exe), Line,
                send => { if (native) _suspectSend = send; else _suspectClassicSend = send; },
                cts.Token,
                environment: launchEnv,
                partial: Partial);
            Log($"{Path.GetFileName(exe)} exited with code {code}.");

            if (native && !cts.IsCancellationRequested)
            {
                var baseDir = Path.GetDirectoryName(exe) ?? SuspectPackage.DirFor(true);
                var foundChild = false;
                for (var attempt = 0; attempt < 16 && !cts.IsCancellationRequested; attempt++)
                {
                    if (HasSuspectNativeProcess(baseDir))
                    {
                        foundChild = true;
                        break;
                    }
                    await Task.Delay(250, cts.Token);
                }
                if (foundChild)
                {
                    Log("Tracking suspect-native.exe...");
                    while (!cts.IsCancellationRequested && HasSuspectNativeProcess(baseDir))
                        await Task.Delay(500, cts.Token);
                    Log("suspect-native.exe exited.");
                }
            }

            ShowRunProblem(diagnosis.Finish(code), Log);
        }
        catch (OperationCanceledException)
        {
            if (native) KillSuspectNativeProcesses(Path.GetDirectoryName(exe) ?? SuspectPackage.DirFor(true));
            Log("Stopped.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
        finally
        {
            if (native) { _suspectSend = null; _suspectCts = null; _suspectRunning = false; }
            else { _suspectClassicSend = null; _suspectClassicCts = null; _suspectClassicRunning = false; }
            cts.Dispose();
            SetStatus("");
            SetSuspectPrompt("");
            UpdatePageRunnerUi();
            DiscordRpcService.ClearBuild();
            if (PlayTimeStop(id) is { } played) Log(played);
        }
    }

    private void SuspectStop(bool native)
    {
        if (native)
        {
            _suspectCts?.Cancel();
            KillSuspectNativeProcesses(SuspectPackage.DirFor(true));
        }
        else
        {
            _suspectClassicCts?.Cancel();
        }
    }

    private static bool HasSuspectNativeProcess(string baseDir)
    {
        var procs = FindSuspectNativeProcesses(baseDir);
        var any = procs.Count > 0;
        foreach (var proc in procs) proc.Dispose();
        return any;
    }

    private static List<Process> FindSuspectNativeProcesses(string baseDir)
    {
        var matches = new List<Process>();
        if (string.IsNullOrWhiteSpace(baseDir)) return matches;
        string fullBase;
        try { fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir)); }
        catch { return matches; }

        Process[] procs;
        try { procs = Process.GetProcessesByName("suspect-native"); }
        catch { return matches; }

        foreach (var proc in procs)
        {
            try
            {
                if (proc.HasExited) { proc.Dispose(); continue; }
                var file = proc.MainModule?.FileName;
                if (file != null && Path.GetFullPath(file).StartsWith(fullBase, StringComparison.OrdinalIgnoreCase))
                    matches.Add(proc);
                else
                    proc.Dispose();
            }
            catch
            {
                proc.Dispose();
            }
        }
        return matches;
    }

    private static void KillSuspectNativeProcesses(string baseDir)
    {
        foreach (var proc in FindSuspectNativeProcesses(baseDir))
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch { }
            finally { proc.Dispose(); }
        }
    }

    /// <summary>The "Installed in" bar for Suspect (Native).</summary>
    private Spot SuspectSpot() => new(RunnerIds.Suspect, "Suspect",
        SuspectPackage.DirFor(true),
        SuspectPackage.ExePathFor(true) != null ? SpotState.Installed : SpotState.NotInstalled, null, null, []);

    /// <summary>The "Installed in" bar for Suspect Classic.</summary>
    private Spot SuspectClassicSpot() => new(RunnerIds.SuspectClassic, "Suspect Classic",
        SuspectPackage.DirFor(false),
        SuspectPackage.ExePathFor(false) != null ? SpotState.Installed : SpotState.NotInstalled, null, null, []);
}
