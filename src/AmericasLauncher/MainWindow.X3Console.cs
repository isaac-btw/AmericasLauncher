// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// The x3Console mod on the Mods page: Install asks which runner it is for, then copies x3Console.dll into that runner's mods folder.
public partial class MainWindow
{
    private bool _x3ConsoleBusy;

    private sealed record X3ConsoleTarget(string Key, string Name, string ModsFolder);

    private static List<X3ConsoleTarget> X3ConsoleTargets() =>
    [
        new("vodka", "Vodka", RunnerService.VodkaModsDirectory),
        new("vodka-rdna", "Vodka-RDNA", Path.Combine(RunnerService.VodkaRdnaRoot, "mods")),
        new("larpcity", "Larpcity", CnfCommunityModsPath),
        new("lmb", "Larp More Better", LmbModsPath),
        new("darner", "Darner", Path.Combine(VictoryHome(), "mods")),
    ];

    /// <summary>Asks which runner x3Console is for. Null when cancelled.</summary>
    private X3ConsoleTarget? AskX3ConsoleTarget()
    {
        var targets = X3ConsoleTargets();
        var radios = targets.Select((t, i) => new RadioButton
        {
            Content = $"{t.Name}   ({t.ModsFolder})",
            GroupName = "X3ConsoleRunner",
            IsChecked = i == 0,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 13,
            Foreground = Themed("Text.Primary")
        }).ToList();
        var stack = new StackPanel();
        stack.Children.Add(Txt("Which runner is x3Console for?", 14, "Text.Heading"));
        foreach (var radio in radios) stack.Children.Add(radio);

        X3ConsoleTarget? chosen = null;
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("Install x3Console", 640, 300);
        ok.Click += (_, _) =>
        {
            var index = radios.FindIndex(r => r.IsChecked == true);
            if (index >= 0) chosen = targets[index];
            win.Close();
        };
        win.Content = DialogLayout(stack, ok, cancel);
        win.ShowDialog();
        return chosen;
    }

    private async void X3ConsoleInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_x3ConsoleBusy) return;
        var target = AskX3ConsoleTarget();
        if (target == null) return;
        var gameFolder = Path.GetDirectoryName(target.ModsFolder);
        if (string.IsNullOrEmpty(gameFolder) || !Directory.Exists(gameFolder))
        {
            LocBox.Show($"{target.Name} is not installed yet. Install it first, then install x3Console.", "Install x3Console",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _x3ConsoleBusy = true;
        X3ConsoleStatusText.Text = $"Installing for {target.Name}...";
        try
        {
            var releases = await X3ConsoleService.ListAsync(ApiHttp);
            if (releases.Count == 0) throw new InvalidOperationException("No x3Console release with a vX.Y.Z tag was found.");
            var release = releases[0];
            var dll = await X3ConsoleService.DownloadDllAsync(ApiHttp, release, Log, CancellationToken.None);
            Directory.CreateDirectory(target.ModsFolder);
            File.Copy(dll, Path.Combine(target.ModsFolder, X3ConsoleService.Dll), overwrite: true);
            X3ConsoleService.SetInstalled(target.Key, release.Tag);
            X3ConsoleStatusText.Text = $"Installed for {target.Name}: {release.Tag}.";
            Log($"[ok] x3Console {release.Tag} installed for {target.Name} in {target.ModsFolder}.");
        }
        catch (Exception ex)
        {
            Log("[!!] x3Console: " + ex.Message);
            X3ConsoleStatusText.Text = "Install did not finish. Check the log.";
        }
        finally
        {
            _x3ConsoleBusy = false;
            RefreshX3ConsolePanel();
        }
    }

    /// <summary>Compares the installed tags with the newest vX.Y.Z release.</summary>
    private async void X3ConsoleCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_x3ConsoleBusy) return;
        _x3ConsoleBusy = true;
        X3ConsoleStatusText.Text = "Checking for updates...";
        try
        {
            var releases = await X3ConsoleService.ListAsync(ApiHttp);
            if (releases.Count == 0) { X3ConsoleStatusText.Text = "No x3Console release with a vX.Y.Z tag was found."; return; }
            var latest = releases[0].Tag;
            var installed = X3ConsoleService.Installed();
            if (installed.Count == 0) X3ConsoleStatusText.Text = $"Latest x3Console is {latest}. Not installed yet.";
            else if (installed.Values.All(t => t == latest)) X3ConsoleStatusText.Text = $"Up to date ({latest}).";
            else X3ConsoleStatusText.Text = $"Update available: {latest}. Click Install to update.";
        }
        catch (Exception ex)
        {
            Log("[!!] x3Console: " + ex.Message);
            X3ConsoleStatusText.Text = "Could not check for updates. See the log.";
        }
        finally { _x3ConsoleBusy = false; }
    }

    /// <summary>Deletes only x3Console.dll, from every runner it is installed for.</summary>
    private void X3ConsoleRemove_Click(object sender, RoutedEventArgs e)
    {
        var installed = X3ConsoleService.Installed();
        var targets = X3ConsoleTargets().Where(t => installed.ContainsKey(t.Key)).ToList();
        if (targets.Count == 0)
        {
            LocBox.Show("x3Console is not installed for any runner.", "Remove x3Console", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var names = string.Join(", ", targets.Select(t => t.Name));
        if (LocBox.Show($"Remove x3Console from {names}?\n\nOnly x3Console.dll is deleted. Your other mods stay.",
                "Remove x3Console", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        foreach (var target in targets)
        {
            try { X3ConsoleService.RemoveFrom(target.Key, target.ModsFolder, Log); }
            catch (Exception ex) { Log($"[!!] x3Console {target.Name}: {ex.Message}"); }
        }
        X3ConsoleStatusText.Text = "Removed x3Console.";
        RefreshX3ConsolePanel();
    }

    private void X3ConsoleGitHub_Click(object sender, RoutedEventArgs e) =>
        ExternalLink.Open("https://github.com/" + X3ConsoleService.Repo);

    /// <summary>The card's line and the detail's line: which runners have x3Console, and at which tag.</summary>
    private void RefreshX3ConsolePanel()
    {
        if (X3ConsoleRunnersText == null) return;
        var installed = X3ConsoleService.Installed();
        var names = X3ConsoleTargets().Where(t => installed.ContainsKey(t.Key)).Select(t => $"{t.Name} ({installed[t.Key]})").ToList();
        X3ConsoleRunnersText.Text = names.Count == 0 ? "Not installed for any runner." : "Installed for " + string.Join(", ", names);
    }
}
