// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// GTO - Zombie Mod &amp; GTO-COOP (gtomod/gtomod, Grand Theft Oxygen):
/// - First install downloads the Full ZIP (~390 MB).
/// - Updating an existing installation downloads the Update ZIP (~48 MB).
/// - GTO-COOP (Multiplayer) installs packages\gtomod_multi\ (~0.1 MB), requires both VISE
///   and GTO - Zombie Mod, and automatically updates GTO - Zombie Mod to the matching release.
/// </summary>
public partial class MainWindow
{
    private const string GtoZombiePage = "https://github.com/gtomod/gtomod";
    private const string GtoZombieLatestApi = "https://api.github.com/repos/gtomod/gtomod/releases/latest";

    private static readonly string[] GtoZombiePlugins =
    [
        "gto-profile.asi",
        "gto-limbs.asi",
        "gto-bodies.asi",
        "gto-phone.asi",
    ];

    private string? _gtoZombieLatestTag;
    private string? _gtoZombieFullUrl;
    private string? _gtoZombieUpdateUrl;
    private string? _gtoCoopUrl;
    private bool _gtoZombieBusy;
    private bool _gtoCoopBusy;

    private static bool GtoZombieIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "packages", "grand_theft_oxygen", "scripts", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "packages", "grand_theft_oxygen", "vise.mod.json"))
        || File.Exists(Path.Combine(exeDir, "scripts", "grand_theft_oxygen", "scripts", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "scripts", "grand_theft_oxygen", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "plugins", "gto-bodies.asi"));

    private static bool GtoCoopIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "packages", "gtomod_multi", "plugins", "gto-coop.asi"))
        || File.Exists(Path.Combine(exeDir, "packages", "gtomod_multi", "scripts", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "packages", "gtomod_multi", "vise.mod.json"));

    private static bool IsSuspectNativeTarget(ViseTarget t) =>
        t.Runner.Id == RunnerIds.Suspect
        && string.Equals(t.Label, "Suspect Native", StringComparison.OrdinalIgnoreCase);

    private static string SuspectNativeModsDir() => Path.Combine(SuspectPackage.NativeDir, "mods");

    private string? EffectiveGtoRunnerDir(ViseTarget t)
    {
        if (IsSuspectNativeTarget(t))
            return Directory.Exists(SuspectPackage.NativeDir) ? SuspectPackage.NativeDir : null;
        var dir = ViseRunnerDir(t);
        if (dir == null) return null;
        return t.Runner.Id == RunnerIds.Darner ? (DarnerInstalledViseDir(dir) ?? dir) : dir;
    }

    private static bool ExtractGtoSingleFile(string zipPath, string entrySuffix, string destPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e =>
            !string.IsNullOrEmpty(e.Name)
            && e.FullName.Replace('\\', '/').EndsWith(entrySuffix, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        entry.ExtractToFile(destPath, overwrite: true);
        return true;
    }

    private bool RunnerHasViseForGto(ViseTarget t, string dir) =>
        t.Runner.Id == RunnerIds.WingVIn
        || ViseInstalledVersion(dir) != null
        || (t.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.NativeDir) != null || ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null));

    private List<(ViseTarget T, string Dir)> GtoZombieInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (EffectiveGtoRunnerDir(t) is not { } dir) continue;
            if (GtoZombieIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private List<(ViseTarget T, string Dir)> GtoCoopInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (EffectiveGtoRunnerDir(t) is not { } dir) continue;
            if (GtoCoopIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshGtoZombie()
    {
        var rows = GtoZombieInstalledRows();
        if (GtoZombieStatusText != null)
            GtoZombieStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r =>
                {
                    var k = BatchViseTargetKey(r.T);
                    return _config.GtoZombieInstalled.TryGetValue(k, out var tag) && !string.IsNullOrWhiteSpace(tag)
                        ? $"{r.T.DisplayName} ({tag})"
                        : r.T.DisplayName;
                }));
        if (GtoZombieDeleteButton != null)
            GtoZombieDeleteButton.IsEnabled = rows.Count > 0 && !_gtoZombieBusy && !_gtoCoopBusy;
        if (GtoZombieInstallButton != null)
            GtoZombieInstallButton.IsEnabled = !_gtoZombieBusy && !_gtoCoopBusy;
        if (GtoZombieCheckButton != null)
            GtoZombieCheckButton.IsEnabled = !_gtoZombieBusy && !_gtoCoopBusy;
    }

    private void RefreshGtoCoop()
    {
        if (GtoCoopStatusText == null) return;
        var rows = GtoCoopInstalledRows();
        GtoCoopStatusText.Text = rows.Count == 0
            ? "Not installed for any runner."
            : "Installed for: " + string.Join(", ", rows.Select(r =>
            {
                var k = BatchViseTargetKey(r.T);
                return _config.GtoCoopInstalled.TryGetValue(k, out var tag) && !string.IsNullOrWhiteSpace(tag)
                    ? $"{r.T.DisplayName} ({tag})"
                    : r.T.DisplayName;
            }));
        if (GtoCoopDeleteButton != null)
            GtoCoopDeleteButton.IsEnabled = rows.Count > 0 && !_gtoCoopBusy && !_gtoZombieBusy;
        if (GtoCoopInstallButton != null)
            GtoCoopInstallButton.IsEnabled = !_gtoCoopBusy && !_gtoZombieBusy;
        if (GtoCoopCheckButton != null)
            GtoCoopCheckButton.IsEnabled = !_gtoCoopBusy && !_gtoZombieBusy;
    }

    private async Task<bool> ResolveGtoZombieLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, GtoZombieLatestApi);
        req.Headers.UserAgent.ParseAdd("AmericasLauncher");
        using var resp = await VodkaSource.Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return false;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        string? fullUrl = null;
        string? updateUrl = null;
        string? coopUrl = null;
        string? fallbackUrl = null;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                if (name.Equals("GTO-COOP.zip", StringComparison.OrdinalIgnoreCase)
                    || (name.Contains("COOP", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                {
                    coopUrl = url;
                }
                else if (name.StartsWith("Grand-Theft-Oxygen-", StringComparison.OrdinalIgnoreCase)
                         && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Contains("Update", StringComparison.OrdinalIgnoreCase))
                        updateUrl = url;
                    else if (name.Contains("Full", StringComparison.OrdinalIgnoreCase))
                        fullUrl = url;
                    else
                        fallbackUrl ??= url;
                }
            }
        }

        fullUrl ??= fallbackUrl;
        if (string.IsNullOrWhiteSpace(fullUrl) && string.IsNullOrWhiteSpace(updateUrl) && string.IsNullOrWhiteSpace(coopUrl))
            return false;

        _gtoZombieLatestTag = tag;
        _gtoZombieFullUrl = fullUrl;
        _gtoZombieUpdateUrl = updateUrl;
        _gtoCoopUrl = coopUrl;
        return true;
    }

    private async void GtoZombieCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_gtoZombieBusy || _gtoCoopBusy) return;
        _gtoZombieBusy = true;
        RefreshGtoZombie();
        RefreshGtoCoop();
        GtoZombieLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveGtoZombieLatestAsync())
            {
                var kinds = new List<string>();
                if (_gtoZombieFullUrl != null) kinds.Add("Full");
                if (_gtoZombieUpdateUrl != null) kinds.Add("Update");
                if (_gtoCoopUrl != null) kinds.Add("COOP");
                GtoZombieLogText.Text = $"Latest release: {_gtoZombieLatestTag} ({string.Join(", ", kinds)})";
            }
            else
            {
                GtoZombieLogText.Text = "Could not find a release ZIP on GitHub.";
            }
        }
        catch (Exception ex) { GtoZombieLogText.Text = "Check failed: " + ex.Message; }
        finally { _gtoZombieBusy = false; RefreshGtoZombie(); RefreshGtoCoop(); }
    }

    private async void GtoZombieInstall_Click(object sender, RoutedEventArgs e) =>
        await InstallGtoZombieAsync();

    private static void ExtractGtoZipFolder(string zipPath, string marker, string destRoot)
    {
        Directory.CreateDirectory(destRoot);
        var fullOut = Path.GetFullPath(destRoot) + Path.DirectorySeparatorChar;
        var slashMarker = "/" + marker;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var normalized = entry.FullName.Replace('\\', '/');
            string? rel = null;
            var idx = normalized.IndexOf(slashMarker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) rel = normalized[(idx + slashMarker.Length)..];
            else if (normalized.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
                rel = normalized[marker.Length..];
            if (string.IsNullOrEmpty(rel)) continue;

            var dest = Path.GetFullPath(Path.Combine(destRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!dest.StartsWith(fullOut, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private static void CopyDirectoryContents(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, file);
            var dst = Path.Combine(dstDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(file, dst, overwrite: true);
        }
    }

    private async Task InstallGtoZombieAsync()
    {
        if (_gtoZombieBusy || _gtoCoopBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: EffectiveGtoRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: RunnerHasViseForGto(r.T, r.Dir!), HasGto: GtoZombieIn(r.Dir!)))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "GTO - Zombie Mod", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, r.HasGto, Box: new CheckBox
        {
            Content = !r.Vise
                ? $"{r.T.DisplayName} (VISE not installed)"
                : r.HasGto
                    ? $"{r.T.DisplayName} (Update)"
                    : $"{r.T.DisplayName} (Full install)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("GTO - Zombie Mod", 440, 380);
        var ok = new Button { Content = "Install / Update", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "GTO - Zombie Mod", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install or update GTO - Zombie Mod:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir, r.HasGto)).ToList() : [];
        if (picked.Count == 0) return;

        // Fresh installs automatically run the Full character/wound builder (takes ~10 min per runner).
        // Updates use the small ~48 MB Update ZIP and skip the character rebuild.
        var includeCharacters = picked.Any(p => !p.HasGto);
        if (includeCharacters)
        {
            if (!RequireGamePaths()) return;
            if (LocBox.Show(
                    "First-time installation includes custom 3D zombie characters, skins, and open wounds built directly from your game files.\n\n" +
                    "This downloads the Full ZIP (~390 MB), takes about 10 minutes per runner, and will NOT install or overwrite VISE.\n\nContinue?",
                    "GTO - Zombie Mod", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                return;
        }

        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "GTO - Zombie Mod");

        _gtoZombieBusy = true;
        RefreshGtoZombie();
        RefreshGtoCoop();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-gto-zombie-{Guid.NewGuid():N}");
        try
        {
            if (_gtoZombieLatestTag == null && !await ResolveGtoZombieLatestAsync())
            {
                GtoZombieLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }

            // Pick Update ZIP (~48 MB) when ALL selected runners already have GTO installed (and not Full Character build).
            // Otherwise download Full ZIP (~390 MB) for fresh installs.
            var allAlreadyInstalled = !includeCharacters && picked.All(p => p.HasGto);
            var useUpdate = allAlreadyInstalled && !string.IsNullOrWhiteSpace(_gtoZombieUpdateUrl);
            var downloadUrl = useUpdate ? _gtoZombieUpdateUrl! : (_gtoZombieFullUrl ?? _gtoZombieUpdateUrl);
            if (string.IsNullOrWhiteSpace(downloadUrl))
            {
                GtoZombieLogText.Text = "Could not find a matching GTO release ZIP on GitHub.";
                return;
            }

            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, useUpdate ? "gto-zombie-update.zip" : "gto-zombie-full.zip");
            GtoZombieLogText.Text = useUpdate
                ? $"Downloading update {_gtoZombieLatestTag} (~48 MB)..."
                : $"Downloading full {_gtoZombieLatestTag} (~390 MB)...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, downloadUrl, zipPath, null, CancellationToken.None);

            GtoZombieLogText.Text = includeCharacters
                ? "Extracting mod package and character/wound builders..."
                : "Extracting mod scripts, plugins, and assets...";
            var gtoDir = Path.Combine(tmp, "grand_theft_oxygen");
            var setupCharsDir = Path.Combine(tmp, "setup", "characters");
            var setupWoundsDir = Path.Combine(tmp, "setup", "wounds");
            ExtractGtoZipFolder(zipPath, "grand_theft_oxygen/", gtoDir);
            if (includeCharacters)
            {
                ExtractGtoZipFolder(zipPath, "setup/characters/", setupCharsDir);
                ExtractGtoZipFolder(zipPath, "setup/wounds/", setupWoundsDir);
            }

            foreach (var (target, dir, _) in picked)
            {
                var oldScriptsMod = Path.Combine(dir, "scripts", "grand_theft_oxygen");
                var dstPackage = Path.Combine(dir, "packages", "grand_theft_oxygen");
                if (Directory.Exists(oldScriptsMod))
                    try { Directory.Delete(oldScriptsMod, recursive: true); } catch { }
                foreach (var asi in GtoZombiePlugins)
                {
                    var stale = Path.Combine(dir, "plugins", asi);
                    try { if (File.Exists(stale)) File.Delete(stale); } catch { }
                }
                if (Directory.Exists(dstPackage))
                    try { Directory.Delete(dstPackage, recursive: true); } catch { }
                CopyDirectoryContents(gtoDir, dstPackage);
                if (IsSuspectNativeTarget(target))
                    ExtractGtoSingleFile(zipPath, "setup/suspect/gto-early.asi", Path.Combine(SuspectNativeModsDir(), "gto-early.asi"));
                if (!string.IsNullOrWhiteSpace(_gtoZombieLatestTag))
                    _config.GtoZombieInstalled[BatchViseTargetKey(target)] = _gtoZombieLatestTag;
            }
            _configService.Save(_config);

            var charNotes = new List<string>();
            if (includeCharacters)
            {
                var pythonExe = Path.Combine(setupCharsDir, "python", "python.exe");
                var addCharsPy = Path.Combine(setupCharsDir, "add_characters.py");
                var buildGutsPy = Path.Combine(setupWoundsDir, "build_guts.py");
                var gtoNotes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GrandTheftOxygen");
                var woundsWork = Path.Combine(gtoNotes, "wounds");
                Directory.CreateDirectory(gtoNotes);

                async Task<int> RunGtoPythonVisibleAsync(string exe, string args, string workDir, Action<string> logFn)
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args,
                        WorkingDirectory = workDir,
                        UseShellExecute = true,
                        CreateNoWindow = false,
                    };
                    using var proc = System.Diagnostics.Process.Start(psi)
                        ?? throw new InvalidOperationException($"Could not start {Path.GetFileName(exe)}.");
                    logFn($"[GTO] Opened console window (PID {proc.Id}): {Path.GetFileName(exe)} {args}");
                    await proc.WaitForExitAsync();
                    return proc.ExitCode;
                }

                foreach (var (target, dir, _) in picked)
                {
                    var log = _runnerLogs.Get(target.Runner.Id).Write;
                    if (!File.Exists(pythonExe) || !File.Exists(addCharsPy))
                    {
                        charNotes.Add($"{target.DisplayName}: custom character builder was missing from the archive.");
                        continue;
                    }
                    GtoZombieLogText.Text = $"Building custom characters & skins for {target.DisplayName} (check the console window)...";
                    log($"[GTO] Running add_characters.py for {dir} (without touching VISE)...");
                    var charExit = await RunGtoPythonVisibleAsync(
                        pythonExe,
                        $"-X utf8 -u \"{addCharsPy}\" add --no-test --runner \"{dir}\"",
                        setupCharsDir,
                        log);
                    if (charExit != 0)
                    {
                        charNotes.Add($"{target.DisplayName}: characters builder exited with code {charExit} (check runner log).");
                        continue;
                    }

                    if (File.Exists(buildGutsPy) && !string.IsNullOrWhiteSpace(_config.GameFolder) && Directory.Exists(_config.GameFolder))
                    {
                        GtoZombieLogText.Text = $"Building open wounds for {target.DisplayName} (check the console window)...";
                        Directory.CreateDirectory(woundsWork);
                        log("[GTO] Running build_guts.py...");
                        var woundExit = await RunGtoPythonVisibleAsync(
                            pythonExe,
                            $"-X utf8 -u \"{buildGutsPy}\" update \"{_config.GameFolder}\" \"{setupCharsDir}\" \"{dir}\" \"{woundsWork}\"",
                            setupWoundsDir,
                            log);
                        try { if (Directory.Exists(woundsWork)) Directory.Delete(woundsWork, recursive: true); } catch { }
                        if (woundExit != 0)
                            charNotes.Add($"{target.DisplayName}: wounds builder exited with code {woundExit} (characters were still installed).");
                    }
                }
            }

            var pkgKind = useUpdate ? "updated via Update ZIP" : "installed";
            var suspectNote = picked.Any(p => IsSuspectNativeTarget(p.T))
                ? " For Suspect Native, start the game one extra time through Suspect so wound holes activate."
                : "";
            GtoZombieLogText.Text = includeCharacters
                ? (charNotes.Count == 0
                    ? $"Installed full {_gtoZombieLatestTag} (with custom characters) into {picked.Count} runner(s). Press HOME to start/stop, END for settings.{suspectNote}"
                    : $"Installed {_gtoZombieLatestTag} into {picked.Count} runner(s) with notes: {string.Join(" | ", charNotes)}{suspectNote}")
                : $"GTO - Zombie Mod {_gtoZombieLatestTag} {pkgKind} in {picked.Count} runner(s). Press HOME to start/stop, END for settings.{suspectNote}";
        }
        catch (Exception ex) { GtoZombieLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _gtoZombieBusy = false;
            RefreshGtoZombie();
            RefreshGtoCoop();
        }
    }

    private void GtoZombieDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = GtoZombieInstalledRows();
        if (rows.Count == 0) return;
        var chosen = AskModDeleteTargets("GTO - Zombie Mod", rows.Select(r => (r, r.T.DisplayName)).ToList());
        if (chosen == null || chosen.Count == 0) return;
        foreach (var (t, dir) in chosen)
        {
            var pkgDir = Path.Combine(dir, "packages", "grand_theft_oxygen");
            try { if (Directory.Exists(pkgDir)) Directory.Delete(pkgDir, recursive: true); } catch { }
            var modDir = Path.Combine(dir, "scripts", "grand_theft_oxygen");
            try { if (Directory.Exists(modDir)) Directory.Delete(modDir, recursive: true); } catch { }
            foreach (var asi in GtoZombiePlugins)
            {
                var p = Path.Combine(dir, "plugins", asi);
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
            if (IsSuspectNativeTarget(t))
            {
                var earlyAsi = Path.Combine(SuspectNativeModsDir(), "gto-early.asi");
                try { if (File.Exists(earlyAsi)) File.Delete(earlyAsi); } catch { }
            }
            _config.GtoZombieInstalled.Remove(BatchViseTargetKey(t));
        }
        _configService.Save(_config);
        GtoZombieLogText.Text = "Removed GTO - Zombie Mod from installed runners.";
        RefreshGtoZombie();
        RefreshGtoCoop();
    }

    private void GtoZombieGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(GtoZombiePage);

    // ---- GTO-COOP (Multiplayer) -----------------------------------------------------------------------------------

    private async void GtoCoopCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_gtoCoopBusy || _gtoZombieBusy) return;
        _gtoCoopBusy = true;
        RefreshGtoCoop();
        RefreshGtoZombie();
        GtoCoopLogText.Text = "Checking GitHub for the latest GTO-COOP release...";
        try
        {
            if (await ResolveGtoZombieLatestAsync() && !string.IsNullOrWhiteSpace(_gtoCoopUrl))
                GtoCoopLogText.Text = $"Latest release: {_gtoZombieLatestTag} (auto-syncs GTO - Zombie Mod)";
            else
                GtoCoopLogText.Text = "Could not find GTO-COOP.zip in the latest release.";
        }
        catch (Exception ex) { GtoCoopLogText.Text = "Check failed: " + ex.Message; }
        finally { _gtoCoopBusy = false; RefreshGtoCoop(); RefreshGtoZombie(); }
    }

    private async void GtoCoopInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_gtoCoopBusy || _gtoZombieBusy) return;
        var candidates = ViseTargets()
            .Select(t => (T: t, Dir: EffectiveGtoRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: RunnerHasViseForGto(r.T, r.Dir!), HasGto: GtoZombieIn(r.Dir!)))
            .ToList();

        if (!candidates.Any(r => r.Vise && r.HasGto))
        {
            LocBox.Show(
                "GTO-COOP requires both VISE and GTO - Zombie Mod.\n\n" +
                "Please install VISE and GTO - Zombie Mod first on at least one runner, then install GTO-COOP.",
                "GTO-COOP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = candidates.Select(r => (r.T, r.Dir, Ready: r.Vise && r.HasGto, Box: new CheckBox
        {
            Content = !r.Vise
                ? $"{r.T.DisplayName} (VISE not installed)"
                : !r.HasGto
                    ? $"{r.T.DisplayName} (Install GTO - Zombie Mod first)"
                    : r.T.DisplayName,
            IsEnabled = r.Vise && r.HasGto,
            IsChecked = r.Vise && r.HasGto && GtoCoopIn(r.Dir),
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();

        var pickedFlag = false;
        var win = NewDialog("GTO-COOP", 460, 400);
        var ok = new Button { Content = "Install / Update", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "GTO-COOP", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install or update GTO-COOP into:", 14, "Text.Heading"));
        var note = new TextBlock
        {
            Text = "Requires VISE & GTO - Zombie Mod. If GTO - Zombie Mod is outdated, it will automatically update to match GTO-COOP.",
            Foreground = ThemeBrushes.Get("Status.Warning"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 10),
        };
        panel.Children.Add(note);
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();

        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : [];
        if (picked.Count == 0) return;
        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "GTO-COOP");

        _gtoCoopBusy = true;
        RefreshGtoCoop();
        RefreshGtoZombie();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-gto-coop-{Guid.NewGuid():N}");
        try
        {
            GtoCoopLogText.Text = "Fetching latest gtomod release...";
            if (!await ResolveGtoZombieLatestAsync() || string.IsNullOrWhiteSpace(_gtoCoopUrl))
            {
                GtoCoopLogText.Text = "Could not find GTO-COOP.zip in the latest release.";
                return;
            }

            Directory.CreateDirectory(tmp);

            // Auto-update GTO - Zombie Mod on any chosen runner whose version doesn't match _gtoZombieLatestTag.
            var outdated = picked.Where(p =>
            {
                var k = BatchViseTargetKey(p.T);
                return !_config.GtoZombieInstalled.TryGetValue(k, out var tag) || !SameTag(tag, _gtoZombieLatestTag ?? "");
            }).ToList();

            if (outdated.Count > 0)
            {
                var gtoUpdateUrl = _gtoZombieUpdateUrl ?? _gtoZombieFullUrl;
                if (!string.IsNullOrWhiteSpace(gtoUpdateUrl))
                {
                    var isUpd = _gtoZombieUpdateUrl != null;
                    GtoCoopLogText.Text = isUpd
                        ? $"Updating GTO - Zombie Mod to {_gtoZombieLatestTag} (~48 MB) to match GTO-COOP..."
                        : $"Updating GTO - Zombie Mod to {_gtoZombieLatestTag} (~390 MB) to match GTO-COOP...";
                    var gtoZip = Path.Combine(tmp, "gto-sync.zip");
                    await ReleaseDownload.DownloadAsync(VodkaSource.Http, gtoUpdateUrl, gtoZip, null, CancellationToken.None);
                    var gtoDir = Path.Combine(tmp, "grand_theft_oxygen");
                    ExtractGtoZipFolder(gtoZip, "grand_theft_oxygen/", gtoDir);
                    foreach (var (t, dir) in outdated)
                    {
                        var dstPkg = Path.Combine(dir, "packages", "grand_theft_oxygen");
                        if (Directory.Exists(dstPkg))
                            try { Directory.Delete(dstPkg, recursive: true); } catch { }
                        CopyDirectoryContents(gtoDir, dstPkg);
                        if (IsSuspectNativeTarget(t))
                            ExtractGtoSingleFile(gtoZip, "setup/suspect/gto-early.asi", Path.Combine(SuspectNativeModsDir(), "gto-early.asi"));
                        if (!string.IsNullOrWhiteSpace(_gtoZombieLatestTag))
                            _config.GtoZombieInstalled[BatchViseTargetKey(t)] = _gtoZombieLatestTag;
                    }
                }
            }

            // Download and extract GTO-COOP.zip into packages\gtomod_multi\
            var coopZip = Path.Combine(tmp, "GTO-COOP.zip");
            GtoCoopLogText.Text = $"Downloading GTO-COOP {_gtoZombieLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _gtoCoopUrl!, coopZip, null, CancellationToken.None);
            var coopDir = Path.Combine(tmp, "gtomod_multi");
            ExtractGtoZipFolder(coopZip, "gtomod_multi/", coopDir);

            foreach (var (t, dir) in picked)
            {
                var dstCoop = Path.Combine(dir, "packages", "gtomod_multi");
                if (Directory.Exists(dstCoop))
                    try { Directory.Delete(dstCoop, recursive: true); } catch { }
                CopyDirectoryContents(coopDir, dstCoop);
                if (!string.IsNullOrWhiteSpace(_gtoZombieLatestTag))
                    _config.GtoCoopInstalled[BatchViseTargetKey(t)] = _gtoZombieLatestTag;
            }
            _configService.Save(_config);

            GtoCoopLogText.Text = outdated.Count > 0
                ? $"Installed GTO-COOP {_gtoZombieLatestTag} and auto-updated GTO - Zombie Mod in {outdated.Count} runner(s)."
                : $"Installed GTO-COOP {_gtoZombieLatestTag} into {picked.Count} runner(s). Press END -> Play -> Co-op.";
        }
        catch (Exception ex) { GtoCoopLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _gtoCoopBusy = false;
            RefreshGtoCoop();
            RefreshGtoZombie();
        }
    }

    private void GtoCoopDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = GtoCoopInstalledRows();
        if (rows.Count == 0) return;
        var chosen = AskModDeleteTargets("GTO-COOP", rows.Select(r => (r, r.T.DisplayName)).ToList());
        if (chosen == null || chosen.Count == 0) return;
        foreach (var (t, dir) in chosen)
        {
            var coopDir = Path.Combine(dir, "packages", "gtomod_multi");
            try { if (Directory.Exists(coopDir)) Directory.Delete(coopDir, recursive: true); } catch { }
            _config.GtoCoopInstalled.Remove(BatchViseTargetKey(t));
        }
        _configService.Save(_config);
        GtoCoopLogText.Text = "Removed GTO-COOP from installed runners.";
        RefreshGtoCoop();
    }

    private void GtoCoopGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(GtoZombiePage);
}
