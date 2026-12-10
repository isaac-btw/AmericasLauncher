// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

/// <summary>
/// VODKA (github.com/skuza-oss/vodka): a prebuilt runner. Install last / Install old on the Launch tab download the
/// release's vodka-win64.zip, check it against the release's SHA256SUMS.txt and unpack it into a folder the user picks;
/// Launch starts vodka.exe with the profile's launch arguments (run "game exe" --execute). Nothing is built, and it has
/// no page of its own. Mods load from the mods folder next to vodka.exe.
/// </summary>
public partial class MainWindow
{
    private const string VodkaId = "vodka";
    private const string VodkaRepo = "skuza-oss/vodka";
    private const string VodkaExeName = "vodka.exe";
    private const string VodkaZipName = "vodka-win64.zip";
    private const string VodkaSumsName = "SHA256SUMS.txt";

    private bool _vodkaBusy;

    private static bool IsVodka(RunnerProfile p) => string.Equals(p.Id, VodkaId, StringComparison.OrdinalIgnoreCase);

    private string VodkaExe => string.IsNullOrWhiteSpace(_config.VodkaFolder) ? "" : Path.Combine(_config.VodkaFolder, VodkaExeName);
    private bool VodkaInstalled => VodkaExe != "" && File.Exists(VodkaExe);

    /// <summary>VODKA shows Install last / Install old in place of Install / Update.</summary>
    private void UpdateVodkaButtons()
    {
        if (VodkaInstallLastButton == null) return;
        var vodka = Selected is { } p && IsVodka(p);
        var prebuilt = vodka || (Selected is { } q && IsLeila(q));
        InstallButton.Visibility = prebuilt ? Visibility.Collapsed : Visibility.Visible;
        VodkaInstallLastButton.Visibility = vodka ? Visibility.Visible : Visibility.Collapsed;
        VodkaInstallOldButton.Visibility = vodka ? Visibility.Visible : Visibility.Collapsed;
        var idle = !_vodkaBusy && _launchCts == null;
        VodkaInstallLastButton.IsEnabled = idle;
        VodkaInstallOldButton.IsEnabled = idle;
    }

    /// <summary>Releases of VODKA that have a vodka-win64.zip, newest first. Install last takes the first one.</summary>
    private static async Task<List<(string Tag, string Label, string Url, string SumsUrl)>> VodkaReleasesAsync()
    {
        var list = new List<(string Tag, string Label, string Url, string SumsUrl)>();
        using var resp = await NvidiaHttp.GetAsync($"https://api.github.com/repos/{VodkaRepo}/releases?per_page=30");
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var draft) && draft.ValueKind == System.Text.Json.JsonValueKind.True) continue;
            var tag = JsonText(rel, "tag_name");
            var name = JsonText(rel, "name");
            string url = "", sumsUrl = "";
            if (rel.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var asset in assets.EnumerateArray())
                {
                    var assetName = JsonText(asset, "name");
                    if (string.Equals(assetName, VodkaZipName, StringComparison.OrdinalIgnoreCase))
                        url = JsonText(asset, "browser_download_url");
                    else if (string.Equals(assetName, VodkaSumsName, StringComparison.OrdinalIgnoreCase))
                        sumsUrl = JsonText(asset, "browser_download_url");
                }
            if (tag.Length == 0 || url.Length == 0) continue;
            list.Add((tag, name.Length > 0 ? name : tag, url, sumsUrl));
        }
        return list;
    }

    private async void VodkaInstallLast_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGamePaths()) return;
        await VodkaInstallAsync(null, null, null);
    }

    private async void VodkaInstallOld_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGamePaths()) return;
        if (_vodkaBusy || _launchCts != null) return;
        _vodkaBusy = true;
        UpdateVodkaButtons();
        List<(string Tag, string Label, string Url, string SumsUrl)> releases;
        try { releases = await VodkaReleasesAsync(); }
        catch (Exception ex)
        {
            Log("Could not load the VODKA releases: " + ex.Message);
            return;
        }
        finally
        {
            _vodkaBusy = false;
            UpdateVodkaButtons();
        }

        if (releases.Count == 0)
        {
            LocBox.Show("No releases with a vodka-win64.zip were found.", "VODKA", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = NewDialog("Install an older version", 520, 560);
        var list = new StackPanel();
        foreach (var (tag, label, url, sumsUrl) in releases)
        {
            var installed = string.Equals(tag, _config.VodkaTag, StringComparison.OrdinalIgnoreCase);
            var button = new Button
            {
                Content = installed ? $"{label}  (installed)" : label,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = tag
            };
            button.Click += async (_, _) =>
            {
                win.Close();
                await VodkaInstallAsync(tag, url, sumsUrl);
            };
            list.Children.Add(button);
        }
        var scroll = new ScrollViewer { Content = list, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var close = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Choose a release of vodka-win64.zip to download:", 14, "#F8FAFC"), scroll }, close);
        win.ShowDialog();
    }

    /// <summary>
    /// Downloads the release's vodka-win64.zip (the newest release, or the given tag) into a folder the user picks and
    /// unpacks it there. When the release publishes a SHA256SUMS.txt with a vodka-win64.zip line, the download must match
    /// it or nothing is kept; without one the hash is only written to the log.
    /// </summary>
    private async Task VodkaInstallAsync(string? releaseTag, string? downloadUrl, string? sumsUrl)
    {
        if (_vodkaBusy || _launchCts != null) return;
        var dlg = new OpenFolderDialog
        {
            Title = Localizer.T("Choose the folder to unpack vodka-win64.zip into (keep it out of the game folder)"),
            InitialDirectory = Directory.Exists(_config.VodkaFolder) ? _config.VodkaFolder : ""
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;

        var folder = dlg.FolderName;
        var zipPath = Path.Combine(Path.GetTempPath(), "AmericasLauncher-" + VodkaZipName);
        var part = zipPath + ".part";
        _vodkaBusy = true;
        UpdateVodkaButtons();
        Log(releaseTag == null ? "Downloading the newest vodka-win64.zip..." : $"Downloading vodka-win64.zip of release {releaseTag}...");
        try
        {
            var tag = releaseTag ?? "";
            var url = downloadUrl;
            if (url == null)
            {
                var newest = (await VodkaReleasesAsync()).FirstOrDefault();
                if (newest.Url == null) throw new InvalidOperationException("no release with a vodka-win64.zip was found");
                tag = newest.Tag;
                url = newest.Url;
                sumsUrl = newest.SumsUrl;
            }

            using (var resp = await NvidiaHttp.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var input = await resp.Content.ReadAsStreamAsync();
                await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output);
            }

            // The release's SHA256SUMS.txt gives the zip's hash: a listed hash that does not match is not kept.
            string hash;
            await using (var check = File.OpenRead(part))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(check)).ToLowerInvariant();
            var expected = await VodkaExpectedHashAsync(sumsUrl);
            if (expected != null)
            {
                if (!string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"the SHA-256 does not match the SHA256SUMS.txt of {tag}; the zip was not kept");
                Log($"SHA-256 matches the SHA256SUMS.txt of {tag}.");
            }
            else
                Log($"SHA-256 of this release is not listed in the launcher ({hash}); it is not verified.");

            Directory.CreateDirectory(folder);
            Log($"Unpacking {VodkaZipName} into {folder} ...");
            ZipFile.ExtractToDirectory(part, folder, overwriteFiles: true);
            await VodkaInstallRuntimesAsync(folder);
            _config.VodkaFolder = folder;
            _config.VodkaTag = tag;
            _configService.Save(_config);
            Log($"Installed: {VodkaExe}" + (tag.Length > 0 ? $" (release {tag})" : ""));
            Log("NOTE: " + (_profiles.FirstOrDefault(IsVodka)?.Notes ?? ""));
        }
        catch (Exception ex)
        {
            Log("Install failed: " + ex.Message);
        }
        finally
        {
            _vodkaBusy = false;
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
            UpdateVodkaButtons();
            RefreshVersionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// vodka.exe needs the Microsoft Direct3D 12 Agility SDK beside it, or it exits right away, so the unpacked
    /// scripts\get-runtimes.ps1 is run for D3D12 (the one required runtime; DLSS, Streamline and the rest are
    /// optional extras the user can add later with the script or the vodka-launcher.exe GUI). Failure is not
    /// fatal: it is logged with how to fix it. -Destination is passed explicitly because the script's own default
    /// is Join-Path $PSScriptRoot '..', and in Windows PowerShell 5.1 $PSScriptRoot is empty inside param()
    /// defaults, which made Join-Path fail with "cannot bind argument to parameter 'Path' because it is an empty
    /// string"; with -Destination bound that default expression is never evaluated.
    /// </summary>
    private async Task VodkaInstallRuntimesAsync(string folder)
    {
        var script = Path.Combine(folder, "scripts", "get-runtimes.ps1");
        if (!File.Exists(script))
        {
            Log("NOTE: this vodka release has no scripts\\get-runtimes.ps1. If vodka.exe exits right away, install its runtimes with the vodka-launcher.exe GUI.");
            return;
        }
        Log("Installing the Direct3D 12 runtime vodka.exe requires (scripts\\get-runtimes.ps1 -Destination . -Components D3D12)...");
        try
        {
            var psi = new ProcessStartInfo("powershell.exe")
            {
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Destination \"{folder}\" -Components D3D12",
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("powershell.exe did not start");
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            foreach (var line in (await outTask).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(6))
                Log("> " + line);
            if (process.ExitCode != 0)
                throw new InvalidOperationException((await errTask).Trim());
            Log("The Direct3D 12 runtime is in place beside vodka.exe.");
        }
        catch (Exception ex)
        {
            Log($"WARNING: the D3D12 runtime step did not finish ({ex.Message}). vodka.exe needs it beside the exe; run scripts\\get-runtimes.ps1 -Destination . -Components D3D12 in the vodka folder, or use the vodka-launcher.exe GUI.");
        }
    }

    /// <summary>Reads the vodka-win64.zip hash from a release's SHA256SUMS.txt. Null when there is none.</summary>
    private static async Task<string?> VodkaExpectedHashAsync(string? sumsUrl)
    {
        if (string.IsNullOrWhiteSpace(sumsUrl)) return null;
        try
        {
            using var resp = await NvidiaHttp.GetAsync(sumsUrl);
            resp.EnsureSuccessStatusCode();
            var text = await resp.Content.ReadAsStringAsync();
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                // sha256sum format: "<64 hex characters>  <name>" (or one space and a * before a binary-mode name).
                var spaceAt = trimmed.IndexOf(' ');
                if (spaceAt != 64) continue;
                var sum = trimmed[..64];
                if (!sum.All(Uri.IsHexDigit)) continue;
                var file = trimmed[(spaceAt + 1)..].TrimStart('*', ' ');
                if (string.Equals(file, VodkaZipName, StringComparison.OrdinalIgnoreCase)) return sum;
            }
        }
        catch { /* a release without a readable SHA256SUMS.txt: the zip is kept unverified */ }
        return null;
    }

    /// <summary>Launch for VODKA: starts vodka.exe with the profile's launch arguments (run "game exe" --execute).</summary>
    private void LaunchVodka(RunnerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(_config.GameFolder) || string.IsNullOrWhiteSpace(_config.GameExe))
        {
            UpdateMissingPathsBanner();
            Log("Game Folder and Game Exe are not selected. Please select them in Settings.");
            return;
        }
        if (!ConfirmBeforeLaunch()) return;
        // vodka.exe exits right away without its Direct3D 12 Agility SDK: warn before it flashes and closes.
        if (!Directory.Exists(Path.Combine(_config.VodkaFolder, "D3D12")))
            Log("NOTE: there is no D3D12 runtime folder beside vodka.exe. If the game exits right away, run scripts\\get-runtimes.ps1 -Destination . -Components D3D12 in the vodka folder (Install last already tries this), or use the vodka-launcher.exe GUI.");

        var cts = new CancellationTokenSource();
        _launchCts = cts;
        _launchProfile = profile;
        DiscordRpcService.SetBuild(DiscordBuildName(profile));
        SetLaunchUi(true);
        var args = profile.LaunchArgs
            .Replace("{gameFolder}", Path.GetFullPath(_config.GameFolder).TrimEnd('\\', '/'))
            .Replace("{gameExe}", Path.GetFullPath(_config.GameExe));
        try
        {
            var process = Process.Start(new ProcessStartInfo(VodkaExe)
            {
                Arguments = args,
                WorkingDirectory = _config.VodkaFolder,
                UseShellExecute = false
            }) ?? throw new InvalidOperationException("vodka.exe did not start");
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                try { Dispatcher.Invoke(() => EndLaunch(cts)); }
                catch { /* the window is closing */ }
            };
            _runningProcess = process;
            Log($"> {args}");
            Log("Started vodka.exe.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
            EndLaunch(cts);
        }
    }
}
