// SPDX-License-Identifier: GPL-2.0-only
// The runner card reuses one menu for every runner. Catches an entry that stays visible, or still runs the
// previous runner's action, after another card is selected. No other check loads this control.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher;
using AmericasLauncher.Controls;
using AmericasLauncher.Models;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        foreach (var theme in new[] { "DarkColors", "ModernTheme" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/AmericasLauncher;component/Themes/{theme}.xaml", UriKind.Relative)
            });

        var menu = new RunnerMenu();
        // A popup only opens inside a shown window. StaysOpen keeps WPF from closing it when the mouse is elsewhere.
        menu.MenuPopup.StaysOpen = true;
        var window = new Window { Content = menu, Left = -10000, Top = -10000, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var calls = new List<string>();
        menu.SetActions("first", () => calls.Add("first settings"), () => calls.Add("first runtime"), () => calls.Add("first shortcut"));
        menu.SetRuntimeNotice("Files are missing.");
        Check(menu.AttentionDot.Visibility == Visibility.Visible && Equals(menu.MenuButton.ToolTip, "Files are missing."),
            "Missing runtime files are not marked.");

        menu.MenuPopup.IsOpen = true;
        menu.SetActions("first", () => { }, () => { }, () => { });
        Check(menu.MenuPopup.IsOpen, "A refresh of the same runner closes the open menu.");
        menu.SetActions("second", () => calls.Add("second settings"), null, () => calls.Add("second shortcut"));
        Check(!menu.MenuPopup.IsOpen, "The menu stays open after another runner is selected.");
        menu.SetRuntimeNotice(null);
        Check(menu.RuntimeItem.Visibility == Visibility.Collapsed, "Runtime stays visible for a runner without one.");
        Check(menu.AttentionDot.Visibility == Visibility.Collapsed && Equals(menu.MenuButton.ToolTip, "More options"),
            "The previous runner's runtime notice stays visible.");
        Click(menu.GameSettingsItem);
        Click(menu.RuntimeItem);
        Click(menu.ShortcutItem);
        Check(calls.SequenceEqual(["second settings", "second shortcut"]), "Wrong actions: " + string.Join(", ", calls));

        menu.SetActions("third", null, () => calls.Add("third runtime"), () => { });
        Check(menu.GameSettingsItem.Visibility == Visibility.Collapsed && menu.RuntimeItem.Visibility == Visibility.Visible,
            "Entries do not follow the selected runner.");

        Check(MainWindow.InstallLabel(installed: false) == "Install ▾" && MainWindow.InstallLabel(installed: true) == "Reinstall ▾",
            "Wrong install label.");
        // Catches a card with two Install buttons, or with none.
        Check(MainWindow.MainButtonInstalls(false, false, InstallationKind.GitHubRelease, true, false), "A missing release runner has no main Install button.");
        Check(MainWindow.MainButtonInstalls(false, false, InstallationKind.GitSource, false, false), "A missing source runner has no main Install button.");
        Check(!MainWindow.MainButtonInstalls(false, false, InstallationKind.ChannelSource, true, false), "Review Before Build lost its separate steps.");
        Check(!MainWindow.MainButtonInstalls(false, false, InstallationKind.GitSource, false, true), "The choice between release and source is gone.");
        Check(!MainWindow.MainButtonInstalls(true, false, InstallationKind.GitHubRelease, false, false), "An installed runner cannot be played.");
        Check(!MainWindow.MainButtonInstalls(false, true, InstallationKind.GitHubRelease, false, false), "A missing linked copy would be replaced by a download.");
        menu.MenuPopup.IsOpen = true;
        menu.Visibility = Visibility.Collapsed;
        Check(!menu.MenuPopup.IsOpen, "The menu stays open after its page is left.");
        window.Close();
        Console.WriteLine("Runner menu checks passed.");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
