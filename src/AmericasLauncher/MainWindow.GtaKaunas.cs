// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Built-in installer for GTA Kaunas 2 (pauliusmed/gta-kaunas-2), the Lithuanian translation, opened from
/// Mods > Browse Portwatch mods. It asks for the runner, downloads the latest release zip whose SHA-256 matches
/// GitHub, takes only mods/lt_hook.dll and packs/lt_ui.bin from it, and replaces those two files in the runner.
/// </summary>
public partial class MainWindow
{
    private bool _gtaKaunasBusy;
    private static readonly string[] GtaKaunasRunners = ["Vodka", "Larpcity (Community)"];

    private async void GtaKaunasInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_gtaKaunasBusy || ModBusy() || ModInstallBusy) return;
        var rows = MenyooWhere((r, dir) => GtaKaunasRunners.Contains(r.Name) && File.Exists(Path.Combine(dir, r.ExeName)));
        var target = AskRunnerFromRows("Install GTA Kaunas 2", "Which runner is GTA Kaunas 2 for?", rows,
            "No Vodka or Larpcity (Community) runner was found. Install one first.");
        if (target is not { } picked) return;
        var modsDir = ModsDirFor(picked.Runner.Name);
        if (modsDir == null) return;

        _gtaKaunasBusy = true;
        try
        {
            var client = new PortwatchClient();
            var asset = await GtaKaunasPackage.LatestAsync(client, default);
            using var download = await client.DownloadAsync(asset, null, default);
            using var package = GtaKaunasPackage.Prepare(download, asset.Name, modsDir, default);
            var result = package.Install(() => ModsDirFor(picked.Runner.Name), default);
            LocBox.Show(result.Changed == 0
                    ? $"GTA Kaunas 2 {asset.Tag} is already up to date in {picked.Runner.Name}."
                    : $"Installed GTA Kaunas 2 {asset.Tag} in {picked.Runner.Name} ({result.Changed} file(s) updated).\n\nStart the game again to see the translation.",
                "GTA Kaunas 2", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install GTA Kaunas 2: " + ex.Message, "GTA Kaunas 2",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _gtaKaunasBusy = false;
        }
    }
}
