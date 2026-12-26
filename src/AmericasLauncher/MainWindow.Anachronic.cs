// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Anachronic (git.gtahub.st/LITH/anachronic) has a launcher of its own: it asks for the game folder, downloads the
// runtimes, prepares the shaders and keeps its settings and saves beside Anachronic.exe. This launcher only
// downloads, unpacks, updates and starts it.
public partial class MainWindow
{
    private const string AnachronicPage = "https://git.gtahub.st/LITH/anachronic/releases";
    private const string AnachronicLatestApi = "https://git.gtahub.st/api/v1/repos/LITH/anachronic/releases/latest";

    private bool _anachronicBusy;
    private string _anachronicProgress = "";
    private string? _anachronicNote;   // the last result or problem, shown instead of the default status line

    private string AnachronicRoot => string.IsNullOrWhiteSpace(_config.AnachronicFolder)
        ? Path.Combine(Paths.Root, "anachronic") : _config.AnachronicFolder;
    private string AnachronicExe => Path.Combine(AnachronicRoot, AnachronicPackage.Exe);
    private bool AnachronicInstalled => File.Exists(AnachronicExe);

    private string AnachronicStatus =>
        _anachronicBusy ? _anachronicProgress
        : _anachronicNote ?? (!AnachronicInstalled ? "Not installed yet. Click Install."
            : string.IsNullOrEmpty(_config.AnachronicTag) ? "Installed" : $"Installed: release {_config.AnachronicTag}");

    // There is no Uninstall here. The shared clean-up keeps folders named "data", but Anachronic's saves
    // can also be in "data-series-s", which it would delete.
    private PageRunnerActions AnachronicActions() => new(
        IsInstalled: () => AnachronicInstalled,
        IsBusy: () => _anachronicBusy,
        IsRunning: () => false, // Anachronic owns its window.
        GetExecutablePath: () => AnachronicExe,
        GetVersionTag: () => _config.AnachronicTag,
        CheckInstalledVersionAsync: async tag => RunnerUpdateCheck.CompareTags(tag, (await GetLatestAnachronicAsync()).Tag),
        ShowStatus: _ => RunnerColorLegendText.Text = AnachronicStatus,
        Install: () => _ = AnachronicInstallAsync(),
        CheckForUpdatesAsync: CheckAnachronicAsync,
        Play: AnachronicOpen_Click,
        OpenSettings: _ => AnachronicOpen_Click(this, new RoutedEventArgs()),
        ReleasesUrl: AnachronicPage)
    {
        Folders = AnachronicFolderActions(),
        PlayLabel = "▶  Open Anachronic",
        ConsoleTip = "Anachronic opens in its own window. The first time, open Get Ready there, then press Play. In the game, F10 opens the settings and F9 shows the frame rate.",
        InstallToolTip = "Downloads the newest stable Anachronic. An update replaces only its program files: saves, settings and mods stay."
    };

    private RunnerFolderActions AnachronicFolderActions() => new(
        GetFolder: () => AnachronicRoot,
        Use: folder =>
        {
            RememberPlayerRunnerFolder(folder);
            // The recorded release belongs to the folder it was unpacked into.
            if (!string.Equals(folder.TrimEnd('\\'), AnachronicRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                _config.AnachronicTag = "";
            SetAnachronicFolder(folder);
        },
        Move: MoveAnachronicFolder);

    private void SetAnachronicFolder(string folder)
    {
        _config.AnachronicFolder = folder;
        _anachronicNote = null;
        _configService.Save(_config);
        SyncPageRunnerStates();
        RefreshLocationBars();
    }

    /// <summary>Moves the whole installation, saves included, to an empty folder on the same drive.</summary>
    private void MoveAnachronicFolder()
    {
        if (_anachronicBusy || !AnachronicInstalled) return;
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
        if (_anachronicBusy) return;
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
        if (_anachronicBusy) return;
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

    private void AnachronicOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!AnachronicInstalled || _anachronicBusy) return;
        try
        {
            Process.Start(new ProcessStartInfo(AnachronicExe) { WorkingDirectory = AnachronicRoot, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _anachronicNote = "Could not start Anachronic.exe: " + ex.Message;
            SyncPageRunnerStates();
        }
    }
}
