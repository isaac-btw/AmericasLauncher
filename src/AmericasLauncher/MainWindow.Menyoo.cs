// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Auto Mod Installer (Mods page): Menyoo DX12 Trainer (joeplenty/menyoo-dx12), in the mod's own "mods folder mode":
/// the zip's dxgi.dll is placed in the mods folder of the chosen runners as MenyooDX12.dll and its menyooStuff folder
/// (config, plugins, cards) is unpacked next to it, so the game loads the trainer without touching the runner's own
/// dxgi.dll. Install downloads the newest release zip, Install old lets the user pick an earlier release. Delete removes
/// only what the mod placed.
/// </summary>
public partial class MainWindow
{
    private const string MenyooApi = "https://api.github.com/repos/joeplenty/menyoo-dx12/releases/latest";
    private const string MenyooReleasesApi = "https://api.github.com/repos/joeplenty/menyoo-dx12/releases?per_page=30";
    private const string MenyooPage = "https://github.com/joeplenty/menyoo-dx12";
    private const string MenyooDllInZip = "dxgi.dll";
    private const string MenyooDllName = "MenyooDX12.dll";
    private const string MenyooStuffInZip = "menyooStuff";
    private const string MenyooStuffName = "menyooStuff";

    // Keys of AppConfig.MenyooInstalled (runner -> installed tag), shared with the other mod installers.
    private const string MenyooKeyDarner = "Darner";
    private const string MenyooKeyVictory = "VIctory";
    private const string MenyooKeyCommunity = "Community";
    private const string MenyooKeyAmd = "AMD";
    private const string MenyooKeyVodka = "Vodka";

    private string? _menyooLatestTag;   // null until "Check for updates" (or Install) has read the release
    private string? _menyooLatestUrl;
    private bool _menyooBusy;

    private static string MenyooRunnerName(string key) => key switch
    {
        MenyooKeyDarner => "Darner",
        MenyooKeyCommunity => "Larpcity (Community)",
        MenyooKeyAmd => "Larp-AMD",
        MenyooKeyVodka => "VODKA",
        _ => "VIctory Based Runners"
    };

    /// <summary>The mods folder the trainer is installed into. VODKA keeps its mods beside vodka.exe.</summary>
    private string? MenyooModsFolder(string key)
    {
        if (key == MenyooKeyVodka)
            return string.IsNullOrWhiteSpace(_config.VodkaFolder) ? null : Path.Combine(_config.VodkaFolder, "mods");
        return key switch
        {
            MenyooKeyDarner => Path.Combine(VictoryHome(), "mods"),
            MenyooKeyCommunity => CnfCommunityModsPath,
            MenyooKeyAmd => CnfAmdModsPath,
            _ => Path.Combine(VictoryBasedHome(), "mods")
        };
    }

    private List<string> MenyooInstalledRunners() =>
        new[] { MenyooKeyDarner, MenyooKeyVictory, MenyooKeyCommunity, MenyooKeyAmd, MenyooKeyVodka }
            .Where(k => _config.MenyooInstalled.ContainsKey(k)).ToList();

    private void RefreshMenyooPanel()
    {
        if (MenyooInstallButton == null) return;
        var installed = MenyooInstalledRunners();
        var hasUpdate = _menyooLatestTag != null && installed.Any(k =>
            !string.Equals(_config.MenyooInstalled[k], _menyooLatestTag, StringComparison.OrdinalIgnoreCase));

        MenyooInstallButton.IsEnabled = !_menyooBusy;
        MenyooCheckButton.IsEnabled = !_menyooBusy;
        MenyooDeleteButton.IsEnabled = !_menyooBusy && installed.Count > 0;

        MenyooRunnersText.Text = installed.Count == 0
            ? Localizer.T("Not installed for any runner.")
            : string.Format(Localizer.T("Installed for: {0}"),
                string.Join(", ", installed.Select(k => $"{MenyooRunnerName(k)} ({_config.MenyooInstalled[k]})")));

        MenyooStatusText.Text = _menyooBusy ? Localizer.T("Working...")
            : _menyooLatestTag == null ? ""
            : hasUpdate ? string.Format(Localizer.T("Update available: {0}"), _menyooLatestTag)
            : installed.Count == 0 ? string.Format(Localizer.T("Latest version: {0}"), _menyooLatestTag)
            : string.Format(Localizer.T("Up to date ({0})."), _menyooLatestTag);
    }

    /// <summary>Reads the tag and the Windows x64 zip URL of one release. The URL is empty when the release has no zip.</summary>
    private static (string Tag, string Url) MenyooReadRelease(System.Text.Json.JsonElement release)
    {
        var tag = JsonText(release, "tag_name");
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = JsonText(asset, "name");
                if (name.StartsWith("Menyoo-DX12", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    return (tag, JsonText(asset, "browser_download_url"));
            }
        }
        return (tag, "");
    }

    /// <summary>Reads the newest release. Returns false (with a message) when it cannot.</summary>
    private async Task<bool> MenyooFetchLatestAsync()
    {
        try
        {
            using var resp = await NvidiaHttp.GetAsync(MenyooApi);
            resp.EnsureSuccessStatusCode();
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var (tag, url) = MenyooReadRelease(doc.RootElement);
            if (tag.Length == 0 || url.Length == 0) throw new InvalidOperationException(Localizer.T("The newest release has no Windows x64 zip."));
            _menyooLatestTag = tag;
            _menyooLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            _menyooLatestTag = null;
            _menyooLatestUrl = null;
            LocBox.Show(string.Format(Localizer.T("Could not read the Menyoo DX12 release page: {0}"), ex.Message), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>Reads up to 30 releases that have a Windows x64 zip, newest first.</summary>
    private static async Task<List<(string Tag, string Url)>> MenyooFetchReleasesAsync()
    {
        var list = new List<(string Tag, string Url)>();
        using var resp = await NvidiaHttp.GetAsync(MenyooReleasesApi);
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return list;
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            var (tag, url) = MenyooReadRelease(release);
            if (tag.Length > 0 && url.Length > 0) list.Add((tag, url));
        }
        return list;
    }

    private async void MenyooCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_menyooBusy) return;
        _menyooBusy = true;
        RefreshMenyooPanel();
        try { await MenyooFetchLatestAsync(); }
        finally { _menyooBusy = false; }
        RefreshMenyooPanel();
    }

    private void MenyooGitHub_Click(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(MenyooPage) { UseShellExecute = true });

    /// <summary>Deletes only what the mod placed, from the runners it is installed for.</summary>
    private void MenyooDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_menyooBusy) return;
        var installed = MenyooInstalledRunners();
        if (installed.Count == 0) return;
        if (LocBox.Show(string.Format(Localizer.T("Delete Menyoo DX12 from: {0}? Other mods are not touched."),
                string.Join(", ", installed.Select(MenyooRunnerName))),
                "Menyoo DX12 Trainer", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        // menyooStuff also holds the user's own saved content (captures, outfits, vehicles, maps): deleting it needs a second yes.
        var alsoStuff = LocBox.Show(Localizer.T("Also delete the menyooStuff folder? It holds the trainer's config and your saved content (captures, outfits, vehicles, maps)."),
                "Menyoo DX12 Trainer", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        var errors = new List<string>();
        foreach (var key in installed)
        {
            try
            {
                var mods = MenyooModsFolder(key);
                if (mods != null)
                {
                    var dll = Path.Combine(mods, MenyooDllName);
                    if (File.Exists(dll)) File.Delete(dll);
                    if (alsoStuff)
                    {
                        var stuff = Path.Combine(mods, MenyooStuffName);
                        if (Directory.Exists(stuff)) Directory.Delete(stuff, true);
                    }
                }
                _config.MenyooInstalled.Remove(key);
            }
            catch (Exception ex) { errors.Add(MenyooRunnerName(key) + ": " + ex.Message); }
        }
        _configService.Save(_config);
        RefreshMenyooPanel();
        RefreshModsPage();
        if (errors.Count > 0)
            LocBox.Show(string.Format(Localizer.T("Could not delete everything: {0}"), string.Join("; ", errors)), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>Asks which runner(s) to install into. Installed runners start checked. Null when cancelled.</summary>
    private List<string>? MenyooAskRunners(List<string> preselected)
    {
        CheckBox RunnerBox(string label, string key, bool enabled = true, string? tooltip = null) => new()
        {
            Content = label,
            IsChecked = enabled && preselected.Contains(key),
            IsEnabled = enabled,
            ToolTip = tooltip,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 13,
            Foreground = System.Windows.Media.Brushes.White
        };
        var darnerBox = RunnerBox("Darner", MenyooKeyDarner);
        var victoryBox = RunnerBox("VIctory Based Runners", MenyooKeyVictory);
        var communityBox = RunnerBox("Larpcity (Community)", MenyooKeyCommunity);
        var amdBox = RunnerBox("Larp-AMD", MenyooKeyAmd);
        var vodkaInstalled = !string.IsNullOrWhiteSpace(_config.VodkaFolder);
        var vodkaBox = RunnerBox("VODKA", MenyooKeyVodka, enabled: vodkaInstalled,
            tooltip: vodkaInstalled ? null : Localizer.T("VODKA is not installed yet. Install it on the Launch page first."));
        var ok = new Button { Content = Localizer.T("Install"), Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = Localizer.T("Cancel"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("Menyoo DX12 Trainer", 460, 430);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (darnerBox.IsChecked != true && victoryBox.IsChecked != true && communityBox.IsChecked != true
                && amdBox.IsChecked != true && vodkaBox.IsChecked != true)
            {
                LocBox.Show(win, Localizer.T("Choose at least one runner."), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        win.Content = DialogLayout(new UIElement[]
        {
            Txt(Localizer.T("Install the Menyoo DX12 trainer (MenyooDX12.dll and menyooStuff) into the mods folder of:"), 14, "#F8FAFC"),
            darnerBox,
            victoryBox,
            communityBox,
            amdBox,
            vodkaBox
        }, ok, cancel);
        win.ShowDialog();
        if (!picked) return null;

        var chosen = new List<string>();
        if (darnerBox.IsChecked == true) chosen.Add(MenyooKeyDarner);
        if (victoryBox.IsChecked == true) chosen.Add(MenyooKeyVictory);
        if (communityBox.IsChecked == true) chosen.Add(MenyooKeyCommunity);
        if (amdBox.IsChecked == true) chosen.Add(MenyooKeyAmd);
        if (vodkaBox.IsChecked == true) chosen.Add(MenyooKeyVodka);
        return chosen;
    }

    private void MenyooInstallMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_menyooBusy) return;
        MenyooInstallMenu.IsOpen = true;
    }

    /// <summary>Install: downloads the newest release zip.</summary>
    private async void MenyooInstallLatest_Click(object sender, RoutedEventArgs e)
    {
        MenyooInstallMenu.IsOpen = false;
        if (_menyooBusy) return;
        if (_menyooLatestTag == null || _menyooLatestUrl == null)
        {
            _menyooBusy = true;
            RefreshMenyooPanel();
            try { await MenyooFetchLatestAsync(); }
            finally { _menyooBusy = false; }
            RefreshMenyooPanel();
            if (_menyooLatestTag == null || _menyooLatestUrl == null) return;
        }
        await MenyooInstallAsync(_menyooLatestTag!, _menyooLatestUrl!);
    }

    /// <summary>Install old: the user picks an earlier release, then the runners, then that release is installed.</summary>
    private async void MenyooInstallOld_Click(object sender, RoutedEventArgs e)
    {
        MenyooInstallMenu.IsOpen = false;
        if (_menyooBusy) return;

        _menyooBusy = true;
        RefreshMenyooPanel();
        List<(string Tag, string Url)> releases;
        try { releases = await MenyooFetchReleasesAsync(); }
        catch (Exception ex)
        {
            LocBox.Show(string.Format(Localizer.T("Could not read the Menyoo DX12 releases: {0}"), ex.Message), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            _menyooBusy = false;
            RefreshMenyooPanel();
        }
        if (releases.Count == 0)
        {
            LocBox.Show(Localizer.T("No Menyoo DX12 release with a Windows x64 zip was found."), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (tag, url) = MenyooPickRelease(releases);
        if (tag == null || url == null) return;
        await MenyooInstallAsync(tag, url);
    }

    /// <summary>Lists the releases, one button each. Returns the picked release, or nulls when closed.</summary>
    private (string? Tag, string? Url) MenyooPickRelease(List<(string Tag, string Url)> releases)
    {
        var win = NewDialog("Install an older Menyoo DX12", 520, 560);
        string? pickedTag = null, pickedUrl = null;
        var stack = new StackPanel();
        foreach (var (tag, url) in releases)
        {
            var label = tag + (string.Equals(tag, _menyooLatestTag, StringComparison.OrdinalIgnoreCase) ? "  " + Localizer.T("(newest)") : "");
            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += (_, _) =>
            {
                pickedTag = tag;
                pickedUrl = url;
                win.Close();
            };
            stack.Children.Add(button);
        }
        var close = new Button { Content = Localizer.T("Close"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[]
        {
            Txt(Localizer.T("Choose a Menyoo DX12 version to download:"), 14, "#F8FAFC"),
            new ScrollViewer { Content = stack, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        }, close);
        win.ShowDialog();
        return (pickedTag, pickedUrl);
    }

    /// <summary>Copies one zip entry into the mods folder (or a subfolder of it), keeping paths inside it.</summary>
    private static void MenyooExtractEntry(ZipArchiveEntry entry, string modsRoot, string relative, string targetName)
    {
        var target = Path.GetFullPath(Path.Combine(modsRoot, relative, targetName));
        if (!target.StartsWith(Path.GetFullPath(modsRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("the zip has an unsafe path: " + entry.FullName);
        if (relative.Length > 0)
        {
            var dir = Path.GetFullPath(Path.Combine(modsRoot, relative));
            if (!dir.StartsWith(Path.GetFullPath(modsRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("the zip has an unsafe path: " + entry.FullName);
            Directory.CreateDirectory(dir);
        }
        entry.ExtractToFile(target, overwrite: true);
    }

    /// <summary>
    /// Downloads one release's zip and installs it into each chosen runner: the zip's dxgi.dll becomes MenyooDX12.dll in
    /// the runner's mods folder and the zip's menyooStuff folder is unpacked next to it (the mod's "mods folder mode").
    /// </summary>
    private async Task MenyooInstallAsync(string tag, string url)
    {
        var chosen = MenyooAskRunners(MenyooInstalledRunners());
        if (chosen == null || chosen.Count == 0) return;
        var zipPath = Path.Combine(Path.GetTempPath(), "AmericasLauncher-MenyooDX12.zip");

        _menyooBusy = true;
        RefreshMenyooPanel();
        var errors = new List<string>();
        try
        {
            Log($"Downloading Menyoo DX12 {tag}...");
            using (var resp = await NvidiaHttp.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(zipPath);
                await resp.Content.CopyToAsync(fs);
            }

            using var zip = ZipFile.OpenRead(zipPath);
            // The release zip wraps everything in a version folder ("Menyoo-DX12-v3.5.0-Windows-x64/...") and
            // ships dxgi.dll in three build variants under bins\ (trainer = clean solo trainer, online = co-op,
            // both), plus one at the wrapper root. The Trainer card installs the trainer variant, then the
            // wrapper-root dll, then bins\both. menyooStuff sits inside the wrapper folder too (the mod's
            // "mods folder mode"), so its entries are matched at any depth and the prefix before it is stripped.
            static string Norm(ZipArchiveEntry en) => en.FullName.Replace('\\', '/');
            var dllEntry = zip.Entries.FirstOrDefault(en => Norm(en).EndsWith("/bins/trainer/" + MenyooDllInZip, StringComparison.OrdinalIgnoreCase))
                ?? zip.Entries.FirstOrDefault(en => Norm(en).EndsWith("/bins/both/" + MenyooDllInZip, StringComparison.OrdinalIgnoreCase))
                ?? zip.Entries.FirstOrDefault(en =>
                {
                    var name = Norm(en);
                    return name.EndsWith("/" + MenyooDllInZip, StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("/bins/", StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("/" + MenyooStuffInZip + "/", StringComparison.OrdinalIgnoreCase);
                })
                ?? zip.Entries.FirstOrDefault(en =>
                {
                    var name = Norm(en);
                    return name.Equals(MenyooDllInZip, StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith("/" + MenyooDllInZip, StringComparison.OrdinalIgnoreCase);
                })
                ?? throw new InvalidDataException(Localizer.T("The zip has no dxgi.dll."));
            var stuffEntries = zip.Entries
                .Where(en => Norm(en).Contains("/" + MenyooStuffInZip + "/", StringComparison.OrdinalIgnoreCase)
                             || Norm(en).StartsWith(MenyooStuffInZip + "/", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (stuffEntries.Count == 0)
                throw new InvalidDataException(Localizer.T("The zip has no menyooStuff folder."));

            foreach (var key in chosen)
            {
                try
                {
                    var mods = MenyooModsFolder(key) ?? throw new InvalidOperationException("VODKA is not installed yet.");
                    Directory.CreateDirectory(mods);
                    MenyooExtractEntry(dllEntry, mods, "", MenyooDllName);
                    foreach (var entry in stuffEntries)
                    {
                        // Zip entry names may use '\' (zips made on Windows) or '/': work on the '/' form. The entry's
                        // own Name keeps the raw form, so the file's name and folder are taken from the normalized path.
                        var normalized = Norm(entry);
                        if (normalized.EndsWith('/')) continue;   // a folder entry; the files create their folders
                        var at = normalized.IndexOf("/" + MenyooStuffInZip + "/", StringComparison.OrdinalIgnoreCase);
                        // after the "menyooStuff/" folder itself, wherever it sits (zip root or wrapper folder)
                        var from = at >= 0 ? at + MenyooStuffInZip.Length + 2 : MenyooStuffInZip.Length + 1;
                        if (from > normalized.Length) continue;
                        var inside = normalized[from..];                                // e.g. "languages/en-US.json"
                        var split = inside.LastIndexOf('/');
                        var dir = split >= 0 ? inside[..split] : "";                    // e.g. "languages", or "" at the root
                        var fileName = split >= 0 ? inside[(split + 1)..] : inside;     // e.g. "en-US.json"
                        MenyooExtractEntry(entry, mods, Path.Combine(MenyooStuffName, dir.Replace('/', Path.DirectorySeparatorChar)), fileName);
                    }
                    // The mod's own updater reads these two files from menyooStuff; write them when the release does
                    // not ship them, so Update-Menyoo.cmd and the in-game update check know the version and mode.
                    var stuffRoot = Path.Combine(mods, MenyooStuffName);
                    var versionFile = Path.Combine(stuffRoot, "version.txt");
                    if (!File.Exists(versionFile)) File.WriteAllText(versionFile, tag + Environment.NewLine);
                    var modeFile = Path.Combine(stuffRoot, "install_mode.txt");
                    if (!File.Exists(modeFile)) File.WriteAllText(modeFile, "trainer" + Environment.NewLine);
                    _config.MenyooInstalled[key] = tag;
                }
                catch (Exception ex) { errors.Add(MenyooRunnerName(key) + ": " + ex.Message); }
            }
            _configService.Save(_config);
            if (errors.Count == 0)
                Log($"Menyoo DX12 {tag} installed as {MenyooDllName} + {MenyooStuffName} in the chosen mods folders.");
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }
        finally
        {
            _menyooBusy = false;
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch (IOException) { }
        }
        RefreshMenyooPanel();
        RefreshModsPage();
        if (errors.Count > 0)
            LocBox.Show(string.Format(Localizer.T("Could not install Menyoo DX12: {0}"), string.Join("; ", errors)), "Menyoo DX12 Trainer", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
