// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Launch page spotlight. The Port Status ranking (portwatch-vi.xyz) changes daily, so the page leads with:
///   - the featured card: the best-ranked runner the user has installed (or the best-ranked one the launcher can
///     install when none is installed yet), with its update state;
///   - the side card: "you are using the best launcher at the moment", or, when another runner is #1, "a new
///     launcher has advanced and marked as top performer" with an Install / Update button.
/// Every start checks the ranking and the featured runner's updates and tells the user (bottom-right notices).
/// The full runner list (Custom Runners and the rest) is folded under "Show all runners".
/// </summary>
public partial class MainWindow
{
    private enum SpotKind { Cnf, Darner, ReVIctory, FoxHound, Profile, External }

    /// <summary>A Port Status entry resolved to something the launcher can install and run.</summary>
    private sealed record SpotTarget(SpotKind Kind, CnfRunner Cnf = CnfRunner.Community, RunnerProfile? Profile = null);

    /// <summary>Latest: checked while not installed, so there is only the newest release to show.</summary>
    private enum SpotUpdate { None, Checking, UpToDate, Available, Unverified, Latest, Failed }

    private bool _spotPlatformSync;

    private static readonly TimeSpan SpotMaxAge = TimeSpan.FromMinutes(15);

    private PortStatusReport? _spotReport;
    private DateTime _spotFetchedUtc;
    private string? _spotError;
    private bool _spotLoading;
    private bool _spotRefreshing;

    private RaceEntry? _spotFeaturedEntry;
    private SpotTarget? _spotFeatured;
    private RaceEntry? _spotLeaderEntry;
    private SpotTarget? _spotLeader;

    // Update state of the featured runner (the key says which runner it belongs to).
    private string _spotUpdKey = "";
    private SpotUpdate _spotUpd = SpotUpdate.None;
    private string _spotUpdLatest = "";
    private string _spotUpdError = "";

    // ---- Start-up ------------------------------------------------------------------------------------------------

    /// <summary>On every start: load the ranking, check the featured runner for updates, then tell the user.</summary>
    private async Task SpotStartupAsync()
    {
        // A small "Checking..." notice, on any page, while the ranking and the update check run. Shown only when
        // they take a moment, so a quick check does not flash it.
        var checking = true;
        async Task ShowCheckingLaterAsync()
        {
            await Task.Delay(400);
            if (checking && NoticeChecking != null) NoticeChecking.Visibility = Visibility.Visible;
        }
        _ = ShowCheckingLaterAsync();
        try
        {
            await RefreshSpotlightAsync(force: true, ensureUpdate: false);
            if (_spotFeatured is { } t && t.Kind != SpotKind.External && SpotInstalled(t))
                await CheckSpotUpdateAsync(t);
        }
        finally
        {
            checking = false;
            if (NoticeChecking != null) NoticeChecking.Visibility = Visibility.Collapsed;
        }
        ShowStartupNotices();
    }

    private void ShowStartupNotices()
    {
        if (NoticeHost == null) return;

        // An update for the runner the user plays.
        if (_spotFeatured is { } t && SpotEffectiveUpdate(t) == SpotUpdate.Available)
        {
            var name = SpotLauncherName(t, _spotFeaturedEntry);
            var installed = SpotInstalledTag(t);
            NoticeUpdateTitle.Text = string.Format(CultureInfo.CurrentCulture, Localizer.T("Update available for {0}"), name);
            NoticeUpdateBody.Text = t.Kind != SpotKind.Profile && installed.Length > 0 && _spotUpdLatest.Length > 0
                ? string.Format(CultureInfo.CurrentCulture, Localizer.T("Version {0} is out. You have {1}."), _spotUpdLatest, installed)
                : Localizer.T("A newer version is available on GitHub.");
            NoticeUpdate.Visibility = Visibility.Visible;
        }

        // A different runner leads Port Status.
        if (_spotLeaderEntry is { } leader && _spotLeader is { } lt && SpotLeaderIsNew())
        {
            var featuredName = _spotFeaturedEntry?.Name ?? (_spotFeatured != null ? SpotLauncherName(_spotFeatured, null) : "");
            NoticeLeaderBody.Text = string.Format(CultureInfo.CurrentCulture,
                Localizer.T("{0} is now #1 on Port Status ({1}), ahead of {2}."), leader.Name, leader.ScoreText, featuredName);
            var supported = lt.Kind != SpotKind.External;
            NoticeLeaderAction.Content = Localizer.T(!supported ? "Open page" : SpotInstalled(lt) ? "Update" : "Install");
            NoticeLeader.Visibility = Visibility.Visible;
        }
    }

    /// <summary>True when the #1 is not the runner the user plays (and the user has one installed).</summary>
    private bool SpotLeaderIsNew() =>
        _spotLeaderEntry != null && _spotFeatured != null && SpotInstalled(_spotFeatured)
        && (_spotFeaturedEntry == null || _spotFeaturedEntry.Rank != _spotLeaderEntry.Rank);

    // ---- Data ---------------------------------------------------------------------------------------------------

    /// <summary>Fetches Port Status when the copy is missing or old (or when forced), then redraws the spotlight.</summary>
    private async Task RefreshSpotlightAsync(bool force, bool ensureUpdate = true)
    {
        RenderSpotlight();   // installed state may have changed since the last visit: redraw from what is cached
        if (!_spotLoading && (force || _spotReport == null || DateTime.UtcNow - _spotFetchedUtc >= SpotMaxAge))
        {
            _spotLoading = true;
            RenderSpotlight();
            try
            {
                // Off the UI thread: the request, the JSON parse and the ranking never hold up the window.
                _spotReport = await Task.Run(() => _portStatus.FetchAsync());
                _spotFetchedUtc = DateTime.UtcNow;
                _spotError = null;
            }
            catch (Exception ex)
            {
                _spotError = ex.Message;
            }
            finally
            {
                _spotLoading = false;
            }
            RenderSpotlight();
        }

        // A runner that became featured (installed something, or the ranking moved) gets its update check.
        if (ensureUpdate && _spotFeatured is { } t && t.Kind != SpotKind.External && SpotInstalled(t)
            && _spotUpdKey != SpotKey(t))
            await CheckSpotUpdateAsync(t);
    }

    /// <summary>Port Status keys a repository as owner/name; the launcher stores full GitHub URLs.</summary>
    private static string NormalizeRepo(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var s = url.Trim().TrimEnd('/');
        if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        var i = s.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) s = s[(i + "github.com/".Length)..];
        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? (parts[0] + "/" + parts[1]).ToLowerInvariant() : "";
    }

    /// <summary>The build key Port Status uses (e.g. "cnf", "larp-amd"): the end of the entry's report link.</summary>
    private static string EntryKey(RaceEntry e)
    {
        var i = e.ReportUrl.LastIndexOf('/');
        return i < 0 ? "" : Uri.UnescapeDataString(e.ReportUrl[(i + 1)..]).ToLowerInvariant();
    }

    private static string SpotKey(SpotTarget t) => $"{t.Kind}:{(t.Kind == SpotKind.Cnf ? t.Cnf.ToString() : "")}:{t.Profile?.Id}";

    /// <summary>Which launcher runner a Port Status entry is, or External when the launcher cannot install it.</summary>
    private SpotTarget MapEntry(RaceEntry e)
    {
        var key = EntryKey(e);
        var repo = NormalizeRepo(e.RepoUrl);
        var name = e.Name.ToLowerInvariant();

        if (key == "cnf" || name == "larpcity" || repo is "larpcity/larp" or "gamingwithhomie/larp")
            return new SpotTarget(SpotKind.Cnf, CnfRunner.Community);
        if (key == "larp-amd" || repo == "iceboerg00/larp-amd")
            return new SpotTarget(SpotKind.Cnf, CnfRunner.Amd);
        if (key == "darner" || name == "darner")
            return new SpotTarget(SpotKind.Darner);
        if (key == "revictory" || repo == ReVIctoryRepo.ToLowerInvariant())
            return new SpotTarget(SpotKind.ReVIctory);
        if (key == "foxhound" || name == "foxhound")
            return new SpotTarget(SpotKind.FoxHound);

        // Any runner card with the same repository (Custom Runners included, once their URL is set).
        if (repo.Length > 0)
        {
            var p = _profiles.FirstOrDefault(x => NormalizeRepo(x.GitUrl) == repo);
            if (p != null) return IsNvidiaProfile(p) ? new SpotTarget(SpotKind.Darner) : new SpotTarget(SpotKind.Profile, Profile: p);
        }
        return new SpotTarget(SpotKind.External);
    }

    private static string CnfFolderOf(CnfRunner r) => r switch
    {
        CnfRunner.Community => CnfCommunityFolder,
        CnfRunner.Amd => CnfAmdFolder,
        _ => string.IsNullOrWhiteSpace(CnfFolderOverride) ? CnfDefaultFolder : CnfFolderOverride,
    };

    /// <summary>The same test as CnfFilesPresent, for any CNF runner (not only the one the CNF page shows).</summary>
    private static bool CnfRunnerInstalled(CnfRunner r)
    {
        var dir = CnfFolderOf(r);
        return Directory.Exists(dir)
            && File.Exists(Path.Combine(dir, "bin", "larp.exe"))
            && (File.Exists(Path.Combine(dir, "series-s.cmd")) || File.Exists(Path.Combine(dir, "series-x.cmd")));
    }

    private bool SpotInstalled(SpotTarget t) => t.Kind switch
    {
        SpotKind.Cnf => CnfRunnerInstalled(t.Cnf),
        SpotKind.Darner => NvidiaInstalled,
        SpotKind.ReVIctory => ReVIctoryInstalled,
        SpotKind.FoxHound => FoxHoundInstalled,
        SpotKind.Profile => t.Profile != null && _runners.IsInstalled(t.Profile),
        _ => false,
    };

    /// <summary>The launcher's own name for the runner (e.g. "Larpcity (Community)").</summary>
    private static string SpotLauncherName(SpotTarget t, RaceEntry? e) => t.Kind switch
    {
        SpotKind.Cnf => CnfDisplayName(t.Cnf),
        SpotKind.Darner => "Darner",
        SpotKind.ReVIctory => "ReVIctory",
        SpotKind.FoxHound => "FoxHound",
        SpotKind.Profile => t.Profile?.Name ?? e?.Name ?? "",
        _ => e?.Name ?? "",
    };

    private string SpotInstalledTag(SpotTarget t) => (t.Kind switch
    {
        SpotKind.Cnf => t.Cnf switch
        {
            CnfRunner.Community => _config.CnfCommunityTag,
            CnfRunner.Amd => _config.CnfAmdTag,
            _ => _config.CnfTag,
        },
        SpotKind.Darner => _config.NvidiaTag,
        SpotKind.ReVIctory => _config.ReVIctoryTag,
        SpotKind.FoxHound => _config.FoxHoundTag,
        _ => "",
    }) ?? "";

    /// <summary>Installed runners in a fixed order, for when Port Status cannot be reached.</summary>
    private IEnumerable<SpotTarget> KnownTargets()
    {
        yield return new SpotTarget(SpotKind.Cnf, CnfRunner.Community);
        yield return new SpotTarget(SpotKind.Cnf, CnfRunner.Amd);
        yield return new SpotTarget(SpotKind.Cnf, CnfRunner.Original);
        yield return new SpotTarget(SpotKind.Darner);
        yield return new SpotTarget(SpotKind.ReVIctory);
        yield return new SpotTarget(SpotKind.FoxHound);
        foreach (var p in _launchProfiles) yield return new SpotTarget(SpotKind.Profile, Profile: p);
    }

    // ---- Updates ------------------------------------------------------------------------------------------------

    /// <summary>The newest release tag of a release-based runner ("" when it has none).</summary>
    private async Task<string> SpotLatestTagAsync(SpotTarget t)
    {
        switch (t.Kind)
        {
            case SpotKind.Cnf when t.Cnf == CnfRunner.Original:
                return JsonText(await GetCnfApiAsync("releases/latest"), "tag_name");
            case SpotKind.Cnf:
            {
                // Same pick as the CNF page: the newest full release with a download for the chosen platform.
                var releases = await GetCommunityApiAsync(t.Cnf, "releases?per_page=30");
                string? firstPre = null;
                if (releases.ValueKind == JsonValueKind.Array)
                    foreach (var release in releases.EnumerateArray())
                    {
                        if (CommunityDownloadUrl(t.Cnf, release, SelectedCommunityPlatform).Length == 0) continue;
                        var tag = JsonText(release, "tag_name");
                        var pre = release.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
                        if (!pre) return tag;
                        firstPre ??= tag;
                    }
                return firstPre ?? "";
            }
            case SpotKind.Darner: return (await GetLatestNvidiaAsync()).Tag;
            case SpotKind.ReVIctory: return (await GetLatestReVIctoryAsync()).Tag;
            case SpotKind.FoxHound: return (await GetLatestFoxHoundAsync()).Tag;
            default: return "";
        }
    }

    /// <summary>Checks the runner for an update and redraws. Release runners compare tags; source runners ask git.</summary>
    private async Task CheckSpotUpdateAsync(SpotTarget t)
    {
        var key = SpotKey(t);
        if (_spotUpd == SpotUpdate.Checking && _spotUpdKey == key) return;
        _spotUpdKey = key;
        _spotUpd = SpotUpdate.Checking;
        _spotUpdLatest = "";
        _spotUpdError = "";
        RenderSpotlight();

        SpotUpdate result;
        var latest = "";
        var error = "";
        try
        {
            if (!SpotInstalled(t))
            {
                // Not installed: show which release Install would download (source runners have none to show).
                if (t.Kind == SpotKind.Profile) result = SpotUpdate.None;
                else
                {
                    latest = await Task.Run(() => SpotLatestTagAsync(t));
                    if (latest.Length == 0) { result = SpotUpdate.Failed; error = Localizer.T("no release was found."); }
                    else result = SpotUpdate.Latest;
                }
            }
            else if (t.Kind == SpotKind.Profile && t.Profile is { } p)
            {
                var status = await Task.Run(() => _runners.CheckForUpdateAsync(p));
                // Source already updated but not built yet counts as an update, as on the runner cards.
                if (status == UpdateStatus.UpToDate && BuiltVersion(p) is { } built)
                {
                    var source = await Task.Run(() => _runners.GetSourceVersionAsync(p));
                    if (source != "" && !string.Equals(source, built, StringComparison.OrdinalIgnoreCase))
                        status = UpdateStatus.UpdateAvailable;
                }
                result = status switch
                {
                    UpdateStatus.UpToDate => SpotUpdate.UpToDate,
                    UpdateStatus.UpdateAvailable => SpotUpdate.Available,
                    UpdateStatus.NotInstalled => SpotUpdate.None,
                    _ => SpotUpdate.Failed,
                };
                if (result == SpotUpdate.UpToDate) p.HealthState = RunnerHealthState.UpToDate;
                else if (result == SpotUpdate.Available) p.HealthState = RunnerHealthState.UpdateAvailable;
                if (result == SpotUpdate.Failed) error = Localizer.T("git could not reach the repository.");
            }
            else
            {
                latest = await Task.Run(() => SpotLatestTagAsync(t));
                var installed = SpotInstalledTag(t);
                if (latest.Length == 0) { result = SpotUpdate.Failed; error = Localizer.T("no release was found."); }
                else if (installed.Length == 0 || installed.Equals("unknown", StringComparison.OrdinalIgnoreCase)) result = SpotUpdate.Unverified;
                else result = string.Equals(installed, latest, StringComparison.OrdinalIgnoreCase) ? SpotUpdate.UpToDate : SpotUpdate.Available;
            }
        }
        catch (Exception ex)
        {
            result = SpotUpdate.Failed;
            error = ex.Message;
        }

        if (_spotUpdKey != key) return;   // another runner became featured meanwhile
        _spotUpd = result;
        _spotUpdLatest = latest;
        _spotUpdError = error;
        RenderSpotlight();
    }

    /// <summary>The update state to show, corrected for an install or update done since the check.</summary>
    private SpotUpdate SpotEffectiveUpdate(SpotTarget t)
    {
        if (_spotUpdKey != SpotKey(t)) return SpotUpdate.None;
        if (!SpotInstalled(t))
            return _spotUpd is SpotUpdate.Checking or SpotUpdate.Latest or SpotUpdate.Failed ? _spotUpd : SpotUpdate.None;
        if (_spotUpd == SpotUpdate.Latest)
        {
            // Checked before it was installed: compare with what got installed.
            var tag = SpotInstalledTag(t);
            return tag.Length == 0 || tag.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? SpotUpdate.Unverified
                : string.Equals(tag, _spotUpdLatest, StringComparison.OrdinalIgnoreCase) ? SpotUpdate.UpToDate : SpotUpdate.Available;
        }
        if (_spotUpd is SpotUpdate.Available or SpotUpdate.Unverified)
        {
            if (t.Kind == SpotKind.Profile)
                return t.Profile?.HealthState == RunnerHealthState.UpToDate ? SpotUpdate.UpToDate : _spotUpd;
            var installed = SpotInstalledTag(t);
            if (_spotUpdLatest.Length > 0 && string.Equals(installed, _spotUpdLatest, StringComparison.OrdinalIgnoreCase))
                return SpotUpdate.UpToDate;
        }
        return _spotUpd;
    }

    // ---- Drawing ------------------------------------------------------------------------------------------------

    private void RenderSpotlight()
    {
        if (SpotNameText == null) return;

        var race = _spotReport?.Race ?? (IReadOnlyList<RaceEntry>)Array.Empty<RaceEntry>();
        var mapped = race.Select(e => (Entry: e, Target: MapEntry(e))).ToList();

        // Featured: best-ranked installed runner; else the best-ranked one the launcher can install; else the #1 itself.
        var installed = mapped.FirstOrDefault(m => m.Target.Kind != SpotKind.External && SpotInstalled(m.Target));
        var installable = mapped.FirstOrDefault(m => m.Target.Kind != SpotKind.External);
        (RaceEntry? Entry, SpotTarget? Target) featured =
            installed.Entry != null ? (installed.Entry, installed.Target)
            : installable.Entry != null ? (installable.Entry, installable.Target)
            : mapped.Count > 0 ? (mapped[0].Entry, mapped[0].Target)
            : (null, null);

        // Port Status unreachable (or empty): fall back to whatever is installed, without ranking.
        if (featured.Entry == null)
        {
            var local = KnownTargets().FirstOrDefault(SpotInstalled);
            featured = (null, local);
        }

        _spotFeaturedEntry = featured.Entry;
        _spotFeatured = featured.Target;
        _spotLeaderEntry = mapped.Count > 0 ? mapped[0].Entry : null;
        _spotLeader = mapped.Count > 0 ? mapped[0].Target : null;

        DrawFeatured(featured.Entry, featured.Target);
        DrawSide(featured.Entry, featured.Target);
    }

    private void DrawFeatured(RaceEntry? e, SpotTarget? t)
    {
        var isInstalled = t != null && SpotInstalled(t);
        SpotFeaturedSpinner.Visibility = _spotLoading ? Visibility.Visible : Visibility.Collapsed;
        SpotUpdatePill.Visibility = Visibility.Collapsed;
        SpotCheckButton.Visibility = Visibility.Collapsed;

        if (t == null && e == null)
        {
            SpotFeaturedLabel.Text = Localizer.T("Your runner");
            SpotRankPill.Visibility = Visibility.Collapsed;
            SpotNameText.Text = _spotLoading ? Localizer.T("Loading...") : Localizer.T("No runner installed");
            SpotScoreText.Text = "";
            SpotSubText.Text = _spotLoading ? "" : Localizer.T("Port Status could not be reached, so there is no ranking to pick from. Use Show all runners below, or Refresh.");
            SpotReachedText.Text = "";
            SpotStatsPanel.Visibility = Visibility.Collapsed;
            SpotPlayButton.Visibility = SpotPlayXButton.Visibility = SpotInstallButton.Visibility = Visibility.Collapsed;
            SpotSetPathButton.Visibility = Visibility.Collapsed;
            SpotPlayingPill.Visibility = SpotStopButton.Visibility = SpotAdvancedButton.Visibility = Visibility.Collapsed;
            SpotOpenPageButton.Visibility = SpotGithubLink.Visibility = Visibility.Collapsed;
            SpotPlatformBox.Visibility = Visibility.Collapsed;
            SpotPathsRow.Visibility = Visibility.Collapsed;
            DrawSpotSettings(null, false);
            return;
        }

        SpotFeaturedLabel.Text = Localizer.T(isInstalled ? "Your runner" : "Top performer");
        if (e != null)
        {
            SpotRankText.Text = e.Rank == 1 ? Localizer.T("#1 on Port Status") : $"#{e.Rank} " + Localizer.T("on Port Status");
            SpotRankPill.Visibility = Visibility.Visible;
            SpotNameText.Text = e.Name;
            SpotScoreText.Text = e.ScoreText;
            SpotReachedText.Text = e.Reached;
            SpotFpsText.Text = e.FpsText;
            SpotFidelityText.Text = e.RenderText;
            SpotMemoryText.Text = e.MemoryText;
            SpotGpuText.Text = e.GpuText;
            SpotStatsPanel.Visibility = Visibility.Visible;
        }
        else
        {
            SpotRankPill.Visibility = Visibility.Collapsed;
            SpotNameText.Text = SpotLauncherName(t!, null);
            SpotScoreText.Text = "";
            SpotReachedText.Text = "";
            SpotStatsPanel.Visibility = Visibility.Collapsed;
        }

        var update = t != null ? SpotEffectiveUpdate(t) : SpotUpdate.None;
        var launcherName = t != null ? SpotLauncherName(t, e) : "";
        string sub;
        if (t == null || t.Kind == SpotKind.External)
            sub = Localizer.T("Not in the launcher yet. Open its page to get it.");
        else if (isInstalled)
        {
            var tag = SpotInstalledTag(t);
            sub = launcherName + " · " + Localizer.T("Installed") + (string.IsNullOrWhiteSpace(tag) ? "" : $" ({tag})");
            if (update is SpotUpdate.Available or SpotUpdate.Unverified && _spotUpdLatest.Length > 0)
                sub += " · " + Localizer.T("Latest") + " " + _spotUpdLatest;
        }
        else sub = launcherName + " · " + Localizer.T("Not installed");
        // Without the game folder and exe nothing can be installed or played: the card asks for them first.
        var needsPath = t != null && t.Kind != SpotKind.External && !GamePathsReady;
        if (needsPath) sub += " · " + Localizer.T("Game path not set");
        SpotSubText.Text = sub;

        DrawUpdatePill(update);

        // Buttons. While the game runs, Play gives way to "Playing (...)" and Stop.
        var isCnf = t?.Kind == SpotKind.Cnf;
        var canRun = t != null && t.Kind != SpotKind.External;
        var playing = t != null ? SpotPlayingLabel(t) : null;
        var isPlaying = playing != null;
        var blocked = needsPath && !isPlaying;   // a game that is already running keeps its Stop button
        SpotSetPathButton.Visibility = blocked ? Visibility.Visible : Visibility.Collapsed;
        SpotPlayingPill.Visibility = SpotStopButton.Visibility = isPlaying ? Visibility.Visible : Visibility.Collapsed;
        if (playing != null) SpotPlayingText.Text = Localizer.T(playing);
        SpotPlayButton.Visibility = canRun && isInstalled && !isPlaying && !blocked ? Visibility.Visible : Visibility.Collapsed;
        SpotPlayButton.Content = Localizer.T(isCnf ? "Play Series S" : t?.Kind == SpotKind.FoxHound ? "Open" : "Play");
        SpotPlayXButton.Visibility = canRun && isInstalled && isCnf && !isPlaying && !blocked ? Visibility.Visible : Visibility.Collapsed;

        // Install / Update: one click installs the newest release. Older releases are on the runner's page (Advanced build).
        var installShown = canRun && !isPlaying && !blocked && (!isInstalled || update == SpotUpdate.Available);
        SpotInstallButton.Visibility = installShown ? Visibility.Visible : Visibility.Collapsed;
        SpotInstallButton.Content = Localizer.T(isInstalled ? "Update" : "Install");

        // Check for updates: on an installed runner it compares versions; before install it shows the newest release.
        SpotCheckButton.Visibility = canRun && !isPlaying && !blocked && (isInstalled || t!.Kind != SpotKind.Profile) ? Visibility.Visible : Visibility.Collapsed;
        SpotCheckButton.IsEnabled = update != SpotUpdate.Checking;
        SpotCheckButton.Content = Localizer.T(update == SpotUpdate.Checking ? "Checking..." : "Check for updates");

        // Larpcity has one download per platform: pick it here, as on the CNF page.
        var showPlatform = installShown && t is { Kind: SpotKind.Cnf, Cnf: CnfRunner.Community };
        SpotPlatformBox.Visibility = showPlatform ? Visibility.Visible : Visibility.Collapsed;
        if (showPlatform) SyncSpotPlatformBox();

        // Advanced build: the runner's own page (older releases, its settings, the full log).
        SpotAdvancedButton.Visibility = canRun ? Visibility.Visible : Visibility.Collapsed;

        // The project link sits at the top left; a runner the launcher cannot install also gets it as its main button.
        var link = SpotLink(e, t);
        var onGithub = e?.HasRepo == true || t?.Kind == SpotKind.Profile;
        SpotGithubLink.Visibility = link != null ? Visibility.Visible : Visibility.Collapsed;
        SpotGithubLinkText.Text = Localizer.T(onGithub ? "Visit runner project on GitHub" : "Visit runner page on Port Status");
        SpotGithubLink.ToolTip = link;
        SpotOpenPageButton.Visibility = link != null && !canRun ? Visibility.Visible : Visibility.Collapsed;

        DrawPaths(t, isInstalled);
        DrawSpotSettings(t, isInstalled);
    }

    // ---- Folders --------------------------------------------------------------------------------------------------

    /// <summary>Where the runner is installed (the folder that holds its exe).</summary>
    private string? SpotRunnerFolder(SpotTarget t) => t.Kind switch
    {
        SpotKind.Cnf => CnfFolderOf(t.Cnf),
        SpotKind.Darner => _config.NvidiaFolder,
        SpotKind.ReVIctory => _config.ReVIctoryFolder,
        SpotKind.FoxHound => FoxHoundRoot,
        SpotKind.Profile when t.Profile != null => Path.GetDirectoryName(RunnerService.ExePath(t.Profile)),
        _ => null,
    };

    /// <summary>The runner's data folder, where data\&lt;TITLE_ID&gt;\saves is created (as on the Save page).</summary>
    private static string? SpotSaveDataFolder(SpotTarget t) => t.Kind switch
    {
        SpotKind.Cnf => Path.Combine(CnfFolderOf(t.Cnf), "data"),
        SpotKind.Darner => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VICTORY_DATA_DIR"))
            ? Path.Combine(VictoryHome(), "data") : Environment.GetEnvironmentVariable("VICTORY_DATA_DIR"),
        SpotKind.ReVIctory or SpotKind.FoxHound or SpotKind.Profile => Path.Combine(VictoryBasedHome(), "data"),
        _ => null,
    };

    /// <summary>The saves folder the Save page shows for this runner; null until the game has created it.</summary>
    private static string? SpotSaveFolder(SpotTarget t) =>
        SpotSaveDataFolder(t) is { } data ? FindSavesFolderIn(data) : null;

    /// <summary>
    /// A path written the way the Save page writes it (%LOCALAPPDATA%\... when it is under it). A long one keeps its
    /// start and its last three folders, so the part that tells folders apart (e.g. data\TITLE_ID\saves) stays visible.
    /// </summary>
    private static string ShortPath(string path)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var s = path.StartsWith(local, StringComparison.OrdinalIgnoreCase) ? "%LOCALAPPDATA%" + path[local.Length..]
            : path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "%USERPROFILE%" + path[home.Length..]
            : path;
        var parts = s.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return s.Length > 44 && parts.Length > 4
            ? parts[0] + "\\…\\" + string.Join("\\", parts[^3..])
            : s;
    }

    private void DrawPaths(SpotTarget? t, bool isInstalled)
    {
        if (t == null || t.Kind == SpotKind.External || !isInstalled)
        {
            SpotPathsRow.Visibility = Visibility.Collapsed;
            return;
        }
        SpotPathsRow.Visibility = Visibility.Visible;

        var runner = SpotRunnerFolder(t);
        var runnerOk = !string.IsNullOrWhiteSpace(runner) && Directory.Exists(runner);
        SpotRunnerFolderButton.IsEnabled = runnerOk;
        SpotRunnerFolderText.Text = runnerOk ? ShortPath(runner!) : Localizer.T("Not found");
        SpotRunnerFolderButton.ToolTip = runnerOk ? runner : null;

        var saves = SpotSaveFolder(t);
        SpotSaveFolderButton.IsEnabled = saves != null;
        SpotSaveFolderText.Text = saves != null ? ShortPath(saves) : Localizer.T("Not created yet: play once and it appears");
        SpotSaveFolderButton.ToolTip = saves ?? (SpotSaveDataFolder(t) is { } data
            ? Path.Combine(data, "<TITLE_ID>", "saves")
            : null);
        ToolTipService.SetShowOnDisabled(SpotSaveFolderButton, true);
    }

    private void SpotRunnerFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t && SpotRunnerFolder(t) is { } dir && Directory.Exists(dir)) OpenFolder(dir);
    }

    private void SpotSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t && SpotSaveFolder(t) is { } dir) OpenFolder(dir);
    }

    private void DrawUpdatePill(SpotUpdate update)
    {
        if (update == SpotUpdate.None) return;
        var (icon, text, fg, bg) = update switch
        {
            SpotUpdate.Checking => ("", "Checking for updates...", "Text.Secondary", "Surface.Inset"),
            SpotUpdate.UpToDate => ("", "Up to date", "Status.Success", "Status.SuccessSoft"),
            SpotUpdate.Available => ("", "Update available", "Status.Warning", "Status.WarningSoft"),
            SpotUpdate.Unverified => ("", "Installed version unknown", "Text.Secondary", "Surface.Inset"),
            SpotUpdate.Latest => ("", "Latest release", "Accent.Light", "Accent.BlueSoft"),
            _ => ("", "Couldn't check for updates", "Status.DangerText", "Status.DangerSoft"),
        };
        SpotUpdateIcon.Text = icon;
        var checking = update == SpotUpdate.Checking;
        SpotUpdateSpinner.Visibility = checking ? Visibility.Visible : Visibility.Collapsed;
        SpotUpdateIcon.Visibility = checking ? Visibility.Collapsed : Visibility.Visible;
        SpotUpdateSpinner.SetResourceReference(Control.ForegroundProperty, fg);
        SpotUpdateText.Text = Localizer.T(text) + (update == SpotUpdate.Latest ? " " + _spotUpdLatest : "");
        SpotUpdateIcon.SetResourceReference(TextBlock.ForegroundProperty, fg);
        SpotUpdateText.SetResourceReference(TextBlock.ForegroundProperty, fg);
        SpotUpdatePill.SetResourceReference(Border.BackgroundProperty, bg);
        SpotUpdatePill.ToolTip = update == SpotUpdate.Failed && _spotUpdError.Length > 0 ? _spotUpdError
            : update == SpotUpdate.Unverified ? Localizer.T("Install the latest release once so the launcher knows which version you have.")
            : null;
        SpotUpdatePill.Visibility = Visibility.Visible;
    }

    private void DrawSide(RaceEntry? featuredEntry, SpotTarget? featured)
    {
        SpotLeaderBlock.Visibility = Visibility.Collapsed;
        SpotLeaderInstallButton.Visibility = SpotLeaderGithubButton.Visibility = Visibility.Collapsed;
        SpotSideCard.SetResourceReference(Border.BorderBrushProperty, "Border.Subtle");
        SpotSideIconBox.SetResourceReference(Border.BackgroundProperty, "Accent.BlueSoft");
        SpotSideIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent.Light");

        var busy = _spotLoading || _spotRefreshing;
        SpotRefreshButton.IsEnabled = !busy;
        SpotRefreshText.Text = Localizer.T(busy ? "Refreshing..." : "Refresh");
        SpotRefreshSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SpotRefreshIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        SpotSideSpinner.Visibility = Visibility.Collapsed;
        SpotSideIcon.Visibility = Visibility.Visible;

        SpotUpdatedText.Text = _spotReport == null ? "" : Localizer.T("Port Status") + " · " + UpdatedAgo(_spotReport.UpdatedAt);

        // No data
        if (_spotReport == null || _spotLeaderEntry == null)
        {
            SpotSideIcon.Text = "";   // error badge
            if (_spotLoading)
            {
                SpotSideSpinner.Visibility = Visibility.Visible;
                SpotSideIcon.Visibility = Visibility.Collapsed;
            }
            SpotSideTitle.Text = Localizer.T(_spotLoading ? "Checking Port Status..." : "Port Status is unreachable");
            SpotSideBody.Text = _spotLoading ? Localizer.T("The ranking changes daily. The top runner is shown here once it loads.")
                : Localizer.T("The ranking could not be loaded") + (string.IsNullOrWhiteSpace(_spotError) ? "." : ": " + _spotError);
            return;
        }

        var leader = _spotLeaderEntry;
        var leaderTarget = _spotLeader!;
        var featuredIsLeader = featuredEntry != null && featuredEntry.Rank == leader.Rank;
        var featuredInstalled = featured != null && SpotInstalled(featured);

        if (featuredIsLeader && featuredInstalled)
        {
            SpotSideIcon.Text = "";   // check mark
            SpotSideIconBox.SetResourceReference(Border.BackgroundProperty, "Status.SuccessSoft");
            SpotSideIcon.SetResourceReference(TextBlock.ForegroundProperty, "Status.Success");
            SpotSideTitle.Text = Localizer.T("You are using the best launcher at the moment");
            SpotSideBody.Text = string.Format(CultureInfo.CurrentCulture,
                Localizer.T("{0} is #1 on Port Status today. The ranking is checked every time the launcher starts; if another launcher takes first place, you'll be told here."), leader.Name);
            return;
        }

        if (featuredIsLeader)
        {
            SpotSideIcon.Text = "";   // download
            SpotSideTitle.Text = Localizer.T("Today's top performer");
            SpotSideBody.Text = Localizer.T("Install it to start playing. The ranking changes daily: this page always leads with the best runner you have installed.");
            return;
        }

        // A different runner leads: the alert, with Install / Update for it.
        SpotSideIcon.Text = "";   // up arrow
        SpotSideCard.SetResourceReference(Border.BorderBrushProperty, "Accent.Blue");
        SpotSideTitle.Text = Localizer.T("A new launcher has advanced and marked as top performer");
        SpotSideBody.Text = featuredEntry != null && featuredInstalled
            ? string.Format(CultureInfo.CurrentCulture, Localizer.T("It now ranks above {0}. Install it to try it; your current runner stays installed."), featuredEntry.Name)
            : Localizer.T("It is #1 on Port Status today.");

        SpotLeaderBlock.Visibility = Visibility.Visible;
        SpotLeaderNameText.Text = leader.Name;
        SpotLeaderScoreText.Text = leader.ScoreText;
        var meta = new List<string>();
        if (leader.FpsText != "-") meta.Add(leader.FpsText);
        if (leader.RenderText != "-") meta.Add(leader.RenderText + " " + Localizer.T("fidelity"));
        if (leader.GpuText != "-") meta.Add(leader.GpuText);
        meta.Add(leader.Reached);
        SpotLeaderMetaText.Text = string.Join(" · ", meta);

        var supported = leaderTarget.Kind != SpotKind.External;
        var leaderInstalled = supported && SpotInstalled(leaderTarget);
        SpotLeaderInstallButton.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
        SpotLeaderInstallButton.Content = Localizer.T(leaderInstalled ? "Update" : "Install");
        var leaderLink = SpotLink(leader, leaderTarget);
        SpotLeaderGithubButton.Visibility = leaderLink != null ? Visibility.Visible : Visibility.Collapsed;
        SpotLeaderGithubButton.Content = Localizer.T(leader.HasRepo ? "GitHub" : "Runner page");
        SpotLeaderGithubButton.Style = (Style)FindResource(supported ? "SecondaryButton" : "PatriotBlueButton");
        if (!supported) SpotLeaderMetaText.Text += Environment.NewLine + Localizer.T("Not in the launcher yet: get it from its page.");
    }

    private static string UpdatedAgo(string iso)
    {
        if (!DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t))
            return Localizer.T("updated");
        var span = DateTimeOffset.UtcNow - t;
        if (span.TotalMinutes < 2) return Localizer.T("updated just now");
        if (span.TotalHours < 1) return string.Format(CultureInfo.CurrentCulture, Localizer.T("updated {0} min ago"), (int)span.TotalMinutes);
        if (span.TotalDays < 1) return string.Format(CultureInfo.CurrentCulture, Localizer.T("updated {0} h ago"), (int)span.TotalHours);
        return string.Format(CultureInfo.CurrentCulture, Localizer.T("updated {0}"), t.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture));
    }

    /// <summary>The page to open for a runner: its GitHub repository, else the launcher's known page, else the Port Status report.</summary>
    private string? SpotLink(RaceEntry? e, SpotTarget? t)
    {
        if (e?.HasRepo == true) return e.RepoUrl;
        if (t != null)
        {
            switch (t.Kind)
            {
                case SpotKind.Cnf: return t.Cnf == CnfRunner.Amd ? AmdPage : t.Cnf == CnfRunner.Community ? CommunityPage : CnfPage;
                case SpotKind.ReVIctory: return "https://github.com/" + ReVIctoryRepo;
                case SpotKind.FoxHound: return FoxHoundPage;
                case SpotKind.Profile when !string.IsNullOrWhiteSpace(t.Profile?.GitUrl): return t.Profile!.GitUrl;
            }
        }
        return string.IsNullOrWhiteSpace(e?.ReportUrl) ? null : e!.ReportUrl;
    }

    // ---- Actions ------------------------------------------------------------------------------------------------

    /// <summary>Installs the newest release (an update when it is installed), using the runner's own page, as Quick Play does.</summary>
    private void SpotInstallOrUpdate(SpotTarget t)
    {
        if (t.Kind == SpotKind.External) return;
        if (!RequireGamePaths()) return;   // the "Set game path" window when they are missing
        var args = new RoutedEventArgs();
        switch (t.Kind)
        {
            case SpotKind.Cnf:
                if (!SpotOpenCnf(t.Cnf)) return;
                CnfInstallLast_Click(this, args);
                break;
            case SpotKind.Darner:
                NvidiaNavButton.IsChecked = true;
                NvidiaInstallLast_Click(this, args);
                break;
            case SpotKind.ReVIctory:
                ReVIctoryNavButton.IsChecked = true;
                ReVIctoryInstallLast_Click(this, args);
                break;
            case SpotKind.FoxHound:
                FoxHoundNavButton.IsChecked = true;
                FoxHoundInstallLast_Click(this, args);
                break;
            case SpotKind.Profile when t.Profile != null:
                RunnerBox.SelectedItem = _launchProfiles.FirstOrDefault(p => p.Id == t.Profile.Id);
                LaunchNavButton.IsChecked = true;   // the log is on this page
                if (_config.ReviewBeforeBuild)
                {
                    AllRunnersToggle.IsChecked = true;   // Build is in the action bar, shown with the full list
                    UpdateSource_Click(this, args);
                }
                else Install_Click(this, args);
                break;
        }
    }

    /// <summary>Starts the runner right here: the page stays on Launch, the card shows "Playing (...)" and Stop.</summary>
    private void SpotPlayTarget(SpotTarget t, bool seriesX)
    {
        var args = new RoutedEventArgs();
        switch (t.Kind)
        {
            case SpotKind.Cnf:
                if (!SpotSelectCnf(t.Cnf)) return;
                if (seriesX) CnfPlayX_Click(this, args); else CnfPlayS_Click(this, args);
                break;
            case SpotKind.Darner:
                NvidiaFramegen_Click(this, args);
                break;
            case SpotKind.ReVIctory:
                ReVIctoryPlay_Click(this, args);
                break;
            case SpotKind.FoxHound:
                FoxHoundOpen_Click(this, args);
                break;
            case SpotKind.Profile when t.Profile != null:
                RunnerBox.SelectedItem = _launchProfiles.FirstOrDefault(p => p.Id == t.Profile.Id);
                Launch_Click(this, args);
                break;
        }
    }

    /// <summary>Shows the CNF page on the given runner; refused while another CNF runner is busy.</summary>
    private bool SpotOpenCnf(CnfRunner r)
    {
        if (!SpotCnfFree(r)) return false;
        OpenCnfSection(r);
        return true;
    }

    /// <summary>Makes the given runner the active CNF runner without leaving this page (for Play).</summary>
    private bool SpotSelectCnf(CnfRunner r)
    {
        if (!SpotCnfFree(r)) return false;
        if (CnfActive != r || !_cnfExpanded) OpenCnfSection(r, navigate: false);
        return true;
    }

    private bool SpotCnfFree(CnfRunner r)
    {
        if ((_cnfBusy || _cnfRunning) && CnfActive != r)
        {
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    /// <summary>What the card shows while the runner's game runs ("Playing (Series X)"); null when it is not running.</summary>
    private string? SpotPlayingLabel(SpotTarget t) => t.Kind switch
    {
        SpotKind.Cnf when _cnfRunning && !_cnfConfiguring && _cnfPlayScript != null && CnfActive == t.Cnf =>
            string.Equals(_cnfPlayScript, "series-x.cmd", StringComparison.OrdinalIgnoreCase) ? "Playing (Series X)" : "Playing (Series S)",
        SpotKind.Darner when _nvidiaRunning => "Playing",
        SpotKind.ReVIctory when _reviRunning => "Playing",
        SpotKind.Profile when _launchCts != null && t.Profile != null && _launchProfile?.Id == t.Profile.Id => "Playing",
        _ => null
    };

    /// <summary>Stop: closes the game and the runner window, as the Stop button on the runner's page does.</summary>
    private void SpotStop_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is not { } t) return;
        var args = new RoutedEventArgs();
        switch (t.Kind)
        {
            case SpotKind.Cnf: CnfStop_Click(this, args); break;
            case SpotKind.Darner: NvidiaStop_Click(this, args); break;
            case SpotKind.ReVIctory: ReVIctoryStop_Click(this, args); break;
            case SpotKind.Profile: StopGame(); break;
        }
    }

    /// <summary>Advanced build: the runner's own page, with older releases, its settings and the full log.</summary>
    private void SpotAdvanced_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is not { } t) return;
        switch (t.Kind)
        {
            case SpotKind.Cnf: SpotOpenCnf(t.Cnf); break;
            case SpotKind.Darner: NvidiaNavButton.IsChecked = true; break;
            case SpotKind.ReVIctory: ReVIctoryNavButton.IsChecked = true; break;
            case SpotKind.FoxHound: FoxHoundNavButton.IsChecked = true; break;
            case SpotKind.Profile when t.Profile != null:
                RunnerBox.SelectedItem = _launchProfiles.FirstOrDefault(p => p.Id == t.Profile.Id);
                AllRunnersToggle.IsChecked = true;   // the full list with Update Source / Build / Launch
                AllRunnersPanel.BringIntoView();
                break;
        }
    }

    private bool _spotRenderQueued;
    private string _spotRunSignature = "";

    /// <summary>
    /// Redraws the card when a runner started, stopped or finished installing (on its own page or here).
    /// Called from every runner's state update, so it only redraws when that state changed.
    /// </summary>
    private void QueueSpotRender()
    {
        if (_spotRenderQueued) return;
        _spotRenderQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _spotRenderQueued = false;
            var signature = string.Join("|", _cnfBusy, _cnfRunning, _cnfConfiguring, _cnfPlayScript, CnfActive,
                _nvidiaBusy, _nvidiaRunning, _reviBusy, _reviRunning, _foxBusy, _launchCts != null, _launchProfile?.Id);
            if (signature == _spotRunSignature) return;
            _spotRunSignature = signature;
            RenderSpotlight();
        });
    }

    private void SpotInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t) SpotInstallOrUpdate(t);
    }

    /// <summary>Shows the saved Larpcity platform (shared with the CNF page's picker).</summary>
    private void SyncSpotPlatformBox()
    {
        var target = SelectedCommunityPlatform;
        _spotPlatformSync = true;
        try
        {
            foreach (ComboBoxItem item in SpotPlatformBox.Items)
                if (string.Equals(item.Content?.ToString(), target, StringComparison.OrdinalIgnoreCase))
                {
                    SpotPlatformBox.SelectedItem = item;
                    break;
                }
        }
        finally { _spotPlatformSync = false; }
    }

    private void SpotPlatform_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_spotPlatformSync || SpotPlatformBox?.SelectedItem is not ComboBoxItem item) return;
        var val = item.Content?.ToString() ?? "Windows-Nvidia";
        if (string.Equals(_config.CnfCommunityPlatform, val, StringComparison.OrdinalIgnoreCase)) return;
        _config.CnfCommunityPlatform = val;
        _configService.Save(_config);
        SyncCnfPlatformBox();   // the CNF page shows the same choice
        if (_spotUpd == SpotUpdate.Latest && _spotFeatured is { } t) _ = CheckSpotUpdateAsync(t);   // its newest release may differ
    }

    private async void SpotCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t) await CheckSpotUpdateAsync(t);
    }

    private void SpotPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t) SpotPlayTarget(t, seriesX: false);
    }

    private void SpotPlayX_Click(object sender, RoutedEventArgs e)
    {
        if (_spotFeatured is { } t) SpotPlayTarget(t, seriesX: true);
    }

    private void SpotGithub_Click(object sender, RoutedEventArgs e)
    {
        if (SpotLink(_spotFeaturedEntry, _spotFeatured) is { } url) OpenSite(url);
    }

    private void SpotLeaderInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_spotLeader is { } t) SpotInstallOrUpdate(t);
    }

    private void SpotLeaderGithub_Click(object sender, RoutedEventArgs e)
    {
        if (SpotLink(_spotLeaderEntry, _spotLeader) is { } url) OpenSite(url);
    }

    /// <summary>Refresh: reloads the ranking, then checks the (possibly new) featured runner for updates.</summary>
    private async void SpotRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_spotRefreshing) return;
        _spotRefreshing = true;
        try
        {
            await RefreshSpotlightAsync(force: true, ensureUpdate: false);
            if (_spotFeatured is { } t && t.Kind != SpotKind.External && SpotInstalled(t))
                await CheckSpotUpdateAsync(t);
        }
        finally
        {
            _spotRefreshing = false;
            RenderSpotlight();
        }
    }

    private void NoticeUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        NoticeUpdate.Visibility = Visibility.Collapsed;
        if (_spotFeatured is { } t) SpotInstallOrUpdate(t);
    }

    private void NoticeUpdateDismiss_Click(object sender, RoutedEventArgs e) => NoticeUpdate.Visibility = Visibility.Collapsed;

    private void NoticeLeaderAction_Click(object sender, RoutedEventArgs e)
    {
        NoticeLeader.Visibility = Visibility.Collapsed;
        if (_spotLeader is not { } t) return;
        if (t.Kind == SpotKind.External)
        {
            if (SpotLink(_spotLeaderEntry, t) is { } url) OpenSite(url);
        }
        else SpotInstallOrUpdate(t);
    }

    private void NoticeLeaderDismiss_Click(object sender, RoutedEventArgs e) => NoticeLeader.Visibility = Visibility.Collapsed;

    private void AllRunnersToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (AllRunnersPanel == null) return;
        var open = AllRunnersToggle.IsChecked == true;
        AllRunnersPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        AllRunnersToggleText.Text = Localizer.T(open ? "Hide all runners" : "Show all runners");
        AllRunnersChevron.Text = open ? "" : "";
    }
}
