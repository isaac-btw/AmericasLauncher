// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private static string JsonText(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private const string DarnerExeName = "darner.exe";
    private const string LegacyDarnerExeName = "victory.exe";

    private sealed record NvidiaRelease(string Tag, string Label, string ExeName, Uri DownloadUrl);

    private static NvidiaRelease? ReadNvidiaRelease(JsonElement release)
    {
        if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            return null;

        var tag = JsonText(release, "tag_name");
        if (tag.Length == 0 || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        var label = JsonText(release, "name");
        NvidiaRelease? legacy = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = JsonText(asset, "name");
            var isDarner = string.Equals(name, DarnerExeName, StringComparison.OrdinalIgnoreCase);
            if (!isDarner && !string.Equals(name, LegacyDarnerExeName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!Uri.TryCreate(JsonText(asset, "browser_download_url"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                continue;

            var version = new NvidiaRelease(tag, label.Length == 0 ? tag : label,
                isDarner ? DarnerExeName : LegacyDarnerExeName, url);
            if (isDarner) return version;
            legacy ??= version;
        }
        return legacy;
    }

    private static async Task<NvidiaRelease?> GetLatestNvidiaReleaseAsync()
    {
        using var resp = await NvidiaHttp.GetAsync($"{NvidiaSite}/api/v1/repos/{NvidiaRepo}/releases/latest");
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return ReadNvidiaRelease(doc.RootElement);
    }

    private static async Task<string> GetLatestNvidiaTagAsync() =>
        (await GetLatestNvidiaReleaseAsync())?.Tag ?? "";

    private static async Task DownloadNvidiaReleaseAsync(NvidiaRelease release, string target, Action<long, long> progress)
    {
        var part = target + ".part";
        try
        {
            using var response = await NvidiaHttp.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await using var input = await response.Content.ReadAsStreamAsync();
                var buffer = new byte[81920];
                long done = 0;
                var lastShown = DateTime.MinValue;
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    if (DateTime.UtcNow - lastShown > TimeSpan.FromMilliseconds(300))
                    {
                        lastShown = DateTime.UtcNow;
                        progress(done, total);
                    }
                }
            }

            File.Move(part, target, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { /* leave the original failure intact */ }
            throw;
        }
    }

    /// <summary>
    /// Install old: lists the releases of the Darner runner (codeberg.org/TrustNo1-Coder/Darner/releases) that
    /// ship a supported Darner executable, and installs the release the user selects.
    /// </summary>
    private async Task ShowNvidiaOldReleasesAsync()
    {
        if (_nvidiaBusy || _nvidiaRunning) return;

        var releases = new List<NvidiaRelease>();
        _nvidiaBusy = true;
        UpdateNvidiaState();
        NvidiaStatusText.Text = "Loading releases...";
        try
        {
            using var resp = await NvidiaHttp.GetAsync($"{NvidiaSite}/api/v1/repos/{NvidiaRepo}/releases?limit=50");
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            foreach (var release in doc.RootElement.EnumerateArray())
                if (ReadNvidiaRelease(release) is { } version)
                    releases.Add(version);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not load the releases: " + ex.Message, "Install old", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            _nvidiaBusy = false;
            UpdateNvidiaState();
        }

        if (releases.Count == 0)
        {
            LocBox.Show("No releases with a Darner executable were found.", "Install old", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = NewDialog("Install an older version", 520, 560);
        var list = new StackPanel();
        foreach (var release in releases)
        {
            var (tag, label, _, _) = release;
            var installed = string.Equals(tag, _config.NvidiaTag, StringComparison.OrdinalIgnoreCase);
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
                await NvidiaInstallAsync(release);
            };
            list.Children.Add(button);
        }
        var scroll = new ScrollViewer { Content = list, Height = 410, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var close = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        win.Content = DialogLayout(new UIElement[] { Txt("Choose a Darner release to download:", 14, "#F8FAFC"), scroll }, close);
        win.ShowDialog();
    }
}
