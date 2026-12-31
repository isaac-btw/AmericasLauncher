// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Anachronic (git.gtahub.st/LITH/anachronic). Install downloads and unpacks its zip. Launch Game prepares the game the
// first time (Services/AnachronicLaunch.cs) and starts bin\larp.exe directly, without opening Anachronic's own launcher.
public partial class MainWindow
{
    private const string AnachronicPage = "https://git.gtahub.st/LITH/anachronic/releases";
    private const string AnachronicLatestApi = "https://git.gtahub.st/api/v1/repos/LITH/anachronic/releases/latest";

    private bool _anachronicBusy;
    private bool _anachronicRunning;   // preparing or playing: Stop ends both
    private CancellationTokenSource? _anachronicCts;
    private string _anachronicProgress = "";
    private string? _anachronicNote;   // the last result or problem, shown instead of the default status line

    private static string AnachronicRoot => StoragePaths.AnachronicRoot;
    private string AnachronicExe => Path.Combine(AnachronicRoot, AnachronicPackage.Exe);
    private bool AnachronicInstalled => File.Exists(AnachronicExe);

    private string AnachronicStatus =>
        _anachronicBusy || _anachronicRunning ? _anachronicProgress
        : _anachronicNote ?? (!AnachronicInstalled ? "Not installed yet. Click Install."
            : string.IsNullOrEmpty(_config.AnachronicTag) ? "Installed" : $"Installed: release {_config.AnachronicTag}");

    private void AnachronicLog(string message) => _runnerLogs.Get(RunnerIds.Anachronic).Write(message);

    // There is no Uninstall here. The shared clean-up keeps folders named "data", but Anachronic's saves
    // can also be in "data-series-s", which it would delete.
    private PageRunnerActions AnachronicActions() => new(
        IsInstalled: () => AnachronicInstalled,
        IsBusy: () => _anachronicBusy,
        IsRunning: () => _anachronicRunning,
        GetExecutablePath: () => AnachronicExe,
        GetVersionTag: () => _config.AnachronicTag,
        CheckInstalledVersionAsync: async tag => RunnerUpdateCheck.CompareTags(tag, (await GetLatestAnachronicAsync()).Tag),
        ShowStatus: _ => RunnerColorLegendText.Text = AnachronicStatus,
        Install: () => _ = AnachronicInstallAsync(),
        CheckForUpdatesAsync: CheckAnachronicAsync,
        Play: AnachronicPlay_Click,
        OpenSettings: _ => AnachronicSettings_Click(this, new RoutedEventArgs()),
        Stop: (_, _) => AnachronicStop(),
        ReleasesUrl: AnachronicPage)
    {
        Folders = AnachronicFolderActions(),
        PlayLabel = "▶  Launch Game",
        InstallToolTip = "Downloads the newest stable Anachronic. An update replaces only its program files: saves, settings and mods stay."
    };

    private RunnerFolderActions AnachronicFolderActions() => new(
        GetFolder: () => AnachronicRoot,
        Use: folder =>
        {
            // The recorded release belongs to the folder it was unpacked into.
            if (!string.Equals(folder.TrimEnd('\\'), AnachronicRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                _config.AnachronicTag = "";
            _storage.UsePlayerFolder(RunnerIds.Anachronic, folder);
            SetAnachronicFolder(folder);
        },
        Move: MoveAnachronicFolder);

    private void SetAnachronicFolder(string folder)
    {
        _config.AnachronicFolder = folder;
        // A folder saved under Runner locations comes first, so it has to follow.
        if (RunnerInstallPaths.TryGet(RunnerIds.Anachronic, out _)) _storage.SetInstallFolder(RunnerIds.Anachronic, folder);
        _anachronicNote = null;
        _configService.Save(_config);
        SyncPageRunnerStates();
        RefreshLocationBars();
    }

    /// <summary>Moves the whole installation, saves included, to an empty folder on the same drive.</summary>
    private void MoveAnachronicFolder()
    {
        if (_anachronicBusy || _anachronicRunning || !AnachronicInstalled) return;
        var source = AnachronicRoot;
        if (PickFolder("Choose the new folder for Anachronic", source) is not { } target
            || string.Equals(target.TrimEnd('\\'), source.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (AnachronicPackage.IsRunningFrom(source)) throw new IOException("Close Anachronic and the game first.");
            AnachronicPackage.Move(source, target);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not move Anachronic: " + ex.Message, "Folders", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        SetAnachronicFolder(target);
    }

    private void SetAnachronicProgress(string text)
    {
        _anachronicProgress = text;
        SyncPageRunnerStates();
    }

    /// <summary>The newest stable release and the address of its program zip (empty when it has none).</summary>
    private static async Task<(string Tag, string Url)> GetLatestAnachronicAsync()
    {
        using var resp = await ApiHttp.GetAsync(AnachronicLatestApi);
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var tag = JsonText(doc.RootElement, "tag_name");
        var url = "";
        if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var asset in assets.EnumerateArray())
                if (AnachronicPackage.IsProgramZip(JsonText(asset, "name"), tag))
                    url = JsonText(asset, "browser_download_url");
        return (tag, url);
    }

    private async Task AnachronicInstallAsync()
    {
        if (_anachronicBusy || _anachronicRunning) return;
        _anachronicBusy = true;
        _anachronicNote = null;
        SetAnachronicProgress("Downloading Anachronic...");
        var target = AnachronicRoot;
        var part = Path.Combine(Path.GetTempPath(), $"AmericasLauncher-anachronic-{Guid.NewGuid():N}.zip");
        try
        {
            if (AnachronicPackage.IsRunningFrom(target)) throw new IOException("Close Anachronic and the game first.");
            var (tag, url) = await GetLatestAnachronicAsync();
            if (url.Length == 0) throw new InvalidOperationException("the latest release has no program zip. Use the Releases page.");

            await ReleaseDownload.DownloadAsync(DownloadHttp, url, part);
            await DownloadCheck.EnsureFileAsync(DownloadHttp, url, part);

            SetAnachronicProgress("Unpacking...");
            if (target != AnachronicRoot) throw new IOException("Anachronic's folder changed. Start the install again.");
            if (AnachronicPackage.IsRunningFrom(target)) throw new IOException("Close Anachronic and the game first.");
            string[] keepOut = [_config.GameFolder, _config.GameExe, Paths.Root, AppContext.BaseDirectory];
            await Task.Run(() => AnachronicPackage.Install(part, target, keepOut));

            _config.AnachronicTag = tag;
            _configService.Save(_config);
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == null)
        {
            // GTA Hub hands downloads to another server, which some routers and providers filter.
            _anachronicNote = "Could not reach the download server. Your router or internet provider may block it. You can also download the zip from the Releases page, unpack it and click Choose folder.";
        }
        catch (Exception ex)
        {
            _anachronicNote = "Install failed: " + ex.Message;
        }
        finally
        {
            try { File.Delete(part); } catch { /* temp file */ }
            _anachronicBusy = false;
            SyncPageRunnerStates();
            RefreshLocationBars();
        }
    }

    private async Task CheckAnachronicAsync()
    {
        if (_anachronicBusy || _anachronicRunning) return;
        _anachronicBusy = true;
        _anachronicNote = null;
        SetAnachronicProgress("Checking for updates...");
        try
        {
            var (tag, _) = await GetLatestAnachronicAsync();
            if (_runnerRegistry.FindProfile(RunnerIds.Anachronic) is { } profile) UpdatePageRelease(profile, tag);
            _anachronicNote = tag.Length == 0 ? "Could not read the latest release."
                : string.Equals(tag, _config.AnachronicTag, StringComparison.OrdinalIgnoreCase) ? $"Up to date (release {tag})."
                : !AnachronicInstalled ? $"Latest release: {tag}. Click Install to download it."
                : string.IsNullOrEmpty(_config.AnachronicTag) ? $"Installed. Latest release: {tag}."
                : $"A new release is available ({_config.AnachronicTag} -> {tag}). Click Install to update.";
        }
        catch
        {
            _anachronicNote = "Could not check for updates (offline?).";
        }
        finally
        {
            _anachronicBusy = false;
            SyncPageRunnerStates();
        }
    }

    private AnachronicLaunch AnachronicGame => new(Path.GetFullPath(AnachronicRoot));

    /// <summary>
    /// Prepares the game when this release has not done so yet, then starts it directly. Anachronic.exe, the
    /// runner's own launcher, is never opened.
    /// </summary>
    private async void AnachronicPlay_Click(object sender, RoutedEventArgs e)
    {
        if (!AnachronicInstalled || _anachronicBusy || _anachronicRunning || BlockedByRunningGame()) return;
        var title = BuiltInRunners.Anachronic.Title;
        var gameExe = ResolveCoroqGameExe();
        var gameFolder = Path.GetDirectoryName(gameExe) ?? "";
        if (AnachronicLaunch.GameProblem(gameFolder) is { } problem)
        {
            LocBox.Show(problem, title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var root = AnachronicRoot;
        if (AnachronicPackage.IsRunningFrom(root))
        {
            LocBox.Show("Close Anachronic and the game first.", title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var game = AnachronicGame;
        var cts = new CancellationTokenSource();
        var playing = false;
        try
        {
            var version = game.Version;
            var ready = game.IsReady(gameFolder, version);
            if (!ready && !game.LicencesAccepted)
            {
                if (LocBox.Show("Before the first start, Anachronic downloads Microsoft's Direct3D 12 runtime and, for a GeForce RTX card, NVIDIA's DLSS files. Then it prepares the game's shaders. This can take from 10 minutes to over an hour and needs about 25 GB. New settings start with the preset 8 GB Fidelity (1440p, DLSS Balanced).\n\nWith Yes you accept Microsoft's and NVIDIA's licences for these files. Start now?",
                        title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                game.Set(("accepted", "true"));
            }
            _anachronicCts = cts;
            _anachronicRunning = true;
            _anachronicNote = null;
            HideRunProblem();
            if (!ready)
            {
                SetAnachronicProgress("Preparing Anachronic...");
                var rtx = await Task.Run(() => HardwareDetect.Current.Gpu.Name.Contains("RTX", StringComparison.OrdinalIgnoreCase));
                await game.PrepareAsync(gameFolder, version, rtx,
                    text => Dispatcher.BeginInvoke(() => { if (_anachronicCts == cts && !playing) SetAnachronicProgress(text); }), AnachronicLog, cts.Token);
            }
            if (game.CopySavesOfOtherConsole(game.Get("console"))) AnachronicLog("This console mode had no saves yet, so it got a copy of the other one's.");

            if (!BeginSharedPlay(BuiltInRunners.Anachronic))
            {
                _anachronicNote = "Could not start with shared saves. The log below says why.";
                return;
            }
            playing = true;
            SetAnachronicProgress("Running...");
            DiscordRpcService.SetBuild(title);
            PlayTimeStart(BuiltInRunners.Anachronic);
            AnachronicLog($"> \"{game.Program}\"");
            var diagnosis = new RunDiagnosis(gameExe);
            var code = await game.PlayAsync(gameFolder, line => { AnachronicLog(line); diagnosis.Watch(line); }, cts.Token);
            _anachronicNote = $"The game ended with code {code}.";
            AnachronicLog(_anachronicNote);
            ShowRunProblem(diagnosis.Finish(code), AnachronicLog);
        }
        catch (OperationCanceledException)
        {
            _anachronicNote = playing ? "Stopped." : "Stopped. The next start goes on from here.";
            AnachronicLog(_anachronicNote);
        }
        catch (Exception ex)
        {
            _anachronicNote = "ERROR: " + ex.Message;
            AnachronicLog(_anachronicNote);
        }
        finally
        {
            _anachronicCts = null;
            _anachronicRunning = false;
            cts.Dispose();
            SyncPageRunnerStates();
            if (playing)
            {
                DiscordRpcService.ClearBuild();
                if (PlayTimeStop(RunnerIds.Anachronic) is { } played) AnachronicLog(played);
            }
        }
    }

    private void AnachronicStop() => _anachronicCts?.Cancel();

    /// <summary>The choices that are made before the game starts. Everything else is in the game, under F10.</summary>
    private void AnachronicSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!AnachronicInstalled || _anachronicBusy || _anachronicRunning) return;
        var game = AnachronicGame;
        var boxes = new List<(string Key, ComboBox Box)>();
        var rows = new List<UIElement> { Txt("These apply from the next start. Resolution, upscaling, frame generation and all other graphics settings are in the game: press F10.") };
        foreach (var (key, label, _, choices) in AnachronicLaunch.Settings)
        {
            var box = new ComboBox { Style = (Style)FindResource("ModernComboBox"), Margin = new Thickness(0, 0, 0, 10) };
            foreach (var (value, text) in choices) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
            var current = game.Get(key);
            box.SelectedIndex = Array.FindIndex(choices, c => c.Value == current);
            boxes.Add((key, box));
            rows.Add(Txt(label, 13, "Text.Body"));
            rows.Add(box);
        }
        var window = NewDialog("Anachronic - Game Settings", 480, 680);
        var save = new Button { Content = "Save", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        save.Click += (_, _) =>
        {
            try
            {
                game.Set(boxes.Select(b => (b.Key, (string)((ComboBoxItem)b.Box.SelectedItem).Tag)).ToArray());
                window.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LocBox.Show("Could not save the settings: " + ex.Message, BuiltInRunners.Anachronic.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        foreach (var row in rows) list.Children.Add(row);
        window.Content = DialogLayout(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, save, cancel);
        window.ShowDialog();
    }
}
