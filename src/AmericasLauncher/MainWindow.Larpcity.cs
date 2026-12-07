// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Larpcity (Community CNF-Larp) as a runner on the Launch page and in Home > Quick Play. It has no install or
/// play code of its own: every action opens Launch > CNF with Larpcity shown and runs that page's own Install last,
/// Play Series S or Play Series X there, so the download, configure.cmd in the log and the game log are the same.
/// </summary>
public partial class MainWindow
{
    private const string LarpcityId = "larpcity";

    private static bool IsLarpcity(RunnerProfile p) => string.Equals(p.Id, LarpcityId, StringComparison.OrdinalIgnoreCase);

    /// <summary>The same files the CNF page looks for, in Larpcity's folder (also after a manual install).</summary>
    private static bool LarpcityInstalled =>
        File.Exists(Path.Combine(CnfCommunityFolder, "series-s.cmd"))
        && File.Exists(Path.Combine(CnfCommunityFolder, "bin", "larp.exe"));

    /// <summary>"s" or "x": the console Launch Game and Quick Play start Larpcity as. Series X until the user picks Series S.</summary>
    private string LarpcityConsole =>
        _config.ConsoleMode.TryGetValue(LarpcityId, out var m) && m == "s" ? "s" : "x";

    /// <summary>
    /// Opens Launch > CNF with Larpcity's sections and log shown. False when the CNF page is busy with another of its
    /// runners, which has to finish first.
    /// </summary>
    private bool ShowLarpcityOnCnfPage()
    {
        CnfNavButton.IsChecked = true;
        if (CnfActive == CnfRunner.Community && _cnfExpanded) return true;
        if (_cnfBusy || _cnfRunning)
        {
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        CnfSelectRunner(CnfRunner.Community);
        return true;
    }

    /// <summary>Install / Update: the CNF page's Install last for Larpcity.</summary>
    private void LarpcityInstall()
    {
        if (!ShowLarpcityOnCnfPage()) return;
        CnfInstallLast_Click(this, new RoutedEventArgs());
    }

    /// <summary>Launch Game / Play: the CNF page's Play Series S or Play Series X for Larpcity.</summary>
    private void LarpcityPlay()
    {
        if (!ShowLarpcityOnCnfPage()) return;
        if (!CnfInstalled)
        {
            UpdateCnfState();   // "Not installed yet. Click Install."
            return;
        }
        _ = CnfRunAsync(LarpcityConsole == "s" ? "series-s.cmd" : "series-x.cmd");
    }

    /// <summary>The tag of the newest Larpcity release that has a Windows download, "" when there is none.</summary>
    private static async Task<string> LarpcityLatestTagAsync()
    {
        var releases = await GetCommunityApiAsync(CnfRunner.Community, "releases?per_page=30");
        if (releases.ValueKind != JsonValueKind.Array) return "";
        foreach (var release in releases.EnumerateArray())
            if (CommunityFullUrl(release).Length > 0) return JsonText(release, "tag_name");
        return "";
    }

    /// <summary>
    /// Quick Play setup for Larpcity: its settings are on the CNF page and in the game (F10), so the setup only asks
    /// which console Play starts. False when cancelled.
    /// </summary>
    private bool AskLarpcityConsole(bool finishSetup)
    {
        var seriesX = new RadioButton { Content = "Xbox Series X", GroupName = "LarpcityConsole", IsChecked = LarpcityConsole != "s", Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = Hex("#F8FAFC") };
        var seriesS = new RadioButton { Content = "Xbox Series S", GroupName = "LarpcityConsole", IsChecked = LarpcityConsole == "s", Margin = new Thickness(0, 0, 0, 8), FontSize = 13, Foreground = Hex("#F8FAFC") };
        var save = new Button
        {
            Content = finishSetup ? "Save and finish setup" : "Save and close", Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(22, 8, 22, 8), IsDefault = true, Margin = new Thickness(0, 0, 8, 0)
        };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("Larpcity (Community)", 460, 300);
        var saved = false;
        save.Click += (_, _) => { saved = true; win.Close(); };
        cancel.Click += (_, _) => win.Close();
        win.Content = DialogLayout(new UIElement[]
        {
            Txt("Play starts the game as:", 14, "#F8FAFC"),
            seriesX,
            seriesS,
            Txt("Everything else is set on Launch > CNF, and in the game with F10.")
        }, save, cancel);
        win.ShowDialog();
        if (!saved) return false;

        _config.ConsoleMode[LarpcityId] = seriesS.IsChecked == true ? "s" : "x";
        _configService.Save(_config);
        UpdateConsoleState();
        return true;
    }
}
