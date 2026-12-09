// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

/// <summary>
/// The game folder and game exe (Settings > Game Folder). Nothing is installed or started without them: the Launch card
/// shows "Set game path" instead of Install and Play, and every Install and Play asks for them in a small window.
/// </summary>
public partial class MainWindow
{
    /// <summary>The exe the CNF runners (LarpCity, Larp-AMD, Original CNF) start from the game folder.</summary>
    private const string CnfGameExeName = "game_scarlett_master.exe";

    /// <summary>The game folder and exe are set, exist, and the exe is inside the folder.</summary>
    private bool GamePathsReady => GamePathProblem(_config.GameFolder, _config.GameExe) == null;

    /// <summary>What is wrong with a game folder and exe, in words for the player; null when both are fine.</summary>
    private static string? GamePathProblem(string? folder, string? exe)
    {
        folder = CleanGamePath(folder);
        exe = CleanGamePath(exe);
        if (folder.Length == 0) return "Choose the folder the game is installed in.";
        if (exe.Length == 0) return "Choose the game's exe.";
        try
        {
            if (!Directory.Exists(folder)) return "That game folder does not exist.";
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "The game exe must be an .exe file.";
            if (!File.Exists(exe)) return "That game exe does not exist.";
            var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            if (!Path.GetFullPath(exe).StartsWith(root, StringComparison.OrdinalIgnoreCase)) return "The game exe must be inside the game folder.";
        }
        catch (Exception) { return "That path is not valid."; }
        return null;
    }

    /// <summary>A pasted path without the quotes "Copy as path" puts around it.</summary>
    private static string CleanGamePath(string? path) => (path ?? "").Trim().Trim('"').Trim();

    /// <summary>The game's exe in a folder: game_scarlett_master.exe, else the only .exe there. Null when it is not clear.</summary>
    private static string? FindGameExe(string folder)
    {
        try
        {
            var known = Path.Combine(folder, CnfGameExeName);
            if (File.Exists(known)) return known;
            var exes = Directory.GetFiles(folder, "*.exe", SearchOption.TopDirectoryOnly);
            return exes.Length == 1 ? exes[0] : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// True when the game folder and exe are ready. When not, the "Set game path" window opens; true once the player
    /// has set them there. Install and Play call this first.
    /// </summary>
    private bool RequireGamePaths()
    {
        if (GamePathsReady) return true;
        if (AskGamePath()) return true;
        UpdateMissingPathsBanner();
        SetStatus("Select Game Folder and Game Exe in Settings before installing a runner.", Hex("#F07272"));
        return false;
    }

    private void SpotSetPath_Click(object sender, RoutedEventArgs e) => AskGamePath();

    /// <summary>Saves the game folder and exe, and shows them everywhere they appear.</summary>
    private void ApplyGamePaths(string folder, string exe)
    {
        GameFolderBox.Text = _config.GameFolder = folder;
        GameExeBox.Text = _config.GameExe = exe;
        _configService.Save(_config);
        UpdateOneClickState();   // the Settings highlight and the game picture follow the Game Folder
        UpdateMissingPathsBanner();
        RenderSpotlight();       // Install and Play come back on the Launch card
    }

    /// <summary>
    /// The "Set game path" window: the game folder and exe, pasted or browsed. Choosing the folder finds the exe in it;
    /// choosing (or pasting) the exe fills in its folder. True when the paths were saved.
    /// </summary>
    private bool AskGamePath()
    {
        var win = NewDialog(Localizer.T("Set game path"), 660, 440);
        win.MinWidth = 520;
        win.MinHeight = 400;
        win.SizeToContent = SizeToContent.Height;
        var saved = false;
        var syncing = false;

        TextBox PathBox(string text, string id)
        {
            var box = new TextBox
            {
                Text = text, Style = (Style)FindResource("ModernTextBox"), FlowDirection = FlowDirection.LeftToRight,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, id);
            return box;
        }
        Button Browse(string id)
        {
            var button = new Button
            {
                Content = Localizer.T("Browse"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(10, 0, 0, 0)
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, id);
            return button;
        }
        Grid Row(TextBox box, Button button)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(box);
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            return row;
        }
        TextBlock Label(string text) => new()
        {
            Text = Localizer.T(text), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Hex("#C9D1DE"),
            Margin = new Thickness(0, 0, 0, 6)
        };

        var folderBox = PathBox(_config.GameFolder, "GamePathFolderBox");
        var exeBox = PathBox(_config.GameExe, "GamePathExeBox");
        var folderBrowse = Browse("GamePathFolderBrowse");
        var exeBrowse = Browse("GamePathExeBrowse");

        // Status: what is still missing, or that the paths are fine.
        var statusIcon = new TextBlock
        {
            FontFamily = (FontFamily)FindResource("Font.Icons"), FontSize = 13, Margin = new Thickness(0, 1, 8, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        var statusText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        status.Children.Add(statusIcon);
        status.Children.Add(statusText);
        statusText.MaxWidth = 560;

        var save = new Button
        {
            Content = Localizer.T("Save"), Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(24, 8, 24, 8),
            IsDefault = true, Margin = new Thickness(0, 0, 8, 0)
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(save, "GamePathSave");
        var cancel = new Button
        {
            Content = Localizer.T("Cancel"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true
        };

        void Refresh()
        {
            var folder = CleanGamePath(folderBox.Text);
            var exe = CleanGamePath(exeBox.Text);
            var problem = GamePathProblem(folder, exe);
            save.IsEnabled = problem == null;
            if (problem != null)
            {
                statusIcon.Text = "";
                statusIcon.Foreground = statusText.Foreground = Hex("#F5A3A3");
                statusText.Text = Localizer.T(problem);
            }
            else if (!string.Equals(Path.GetFileName(exe), CnfGameExeName, StringComparison.OrdinalIgnoreCase)
                     && !File.Exists(Path.Combine(folder, CnfGameExeName)))
            {
                // Allowed (other runners start other exes), but LarpCity and CNF will not find the game here.
                statusIcon.Text = "";
                statusIcon.Foreground = statusText.Foreground = Hex("#E8C06A");
                statusText.Text = Localizer.T("This folder has no game_scarlett_master.exe, the exe LarpCity and CNF start. Check that it is the game's folder.");
            }
            else
            {
                statusIcon.Text = "";
                statusIcon.Foreground = statusText.Foreground = Hex("#4CC38A");
                statusText.Text = Localizer.T("Game found. Save, then Install and Play are ready.");
            }
        }

        folderBox.TextChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                var folder = CleanGamePath(folderBox.Text);
                if (folderBox.Text != folder && folder.Length > 0) { folderBox.Text = folder; folderBox.CaretIndex = folder.Length; }   // no quotes
                // The exe pasted where the folder goes: take it as the exe, and its folder as the folder.
                if (folder.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(folder))
                {
                    exeBox.Text = folder;
                    folderBox.Text = Path.GetDirectoryName(folder) ?? "";
                    folderBox.CaretIndex = folderBox.Text.Length;
                }
                else if (Directory.Exists(folder))
                {
                    var exe = CleanGamePath(exeBox.Text);
                    var inside = exe.Length > 0 && GamePathProblem(folder, exe) == null;
                    if (!inside && FindGameExe(folder) is { } found) exeBox.Text = found;
                }
            }
            finally { syncing = false; }
            Refresh();
        };
        exeBox.TextChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                // An exe outside the folder (or no folder yet): the exe's own folder becomes the game folder.
                var exe = CleanGamePath(exeBox.Text);
                if (exeBox.Text != exe && exe.Length > 0) { exeBox.Text = exe; exeBox.CaretIndex = exe.Length; }   // no quotes
                var folder = CleanGamePath(folderBox.Text);
                if (File.Exists(exe) && (folder.Length == 0 || !Directory.Exists(folder)
                    || GamePathProblem(folder, exe) == "The game exe must be inside the game folder."))
                    folderBox.Text = Path.GetDirectoryName(Path.GetFullPath(exe)) ?? "";
            }
            catch (Exception) { /* a path being typed */ }
            finally { syncing = false; }
            Refresh();
        };

        folderBrowse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = Localizer.T("Select the game folder") };
            var start = CleanGamePath(folderBox.Text);
            if (Directory.Exists(start)) dlg.InitialDirectory = start;
            if (dlg.ShowDialog(win) == true) folderBox.Text = dlg.FolderName;
        };
        exeBrowse.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = Localizer.T("Select the game exe (Game.exe)"),
                Filter = Localizer.T("Game executable (*.exe)") + "|*.exe|" + Localizer.T("All files") + "|*.*"
            };
            var start = CleanGamePath(folderBox.Text);
            if (Directory.Exists(start)) dlg.InitialDirectory = start;
            if (dlg.ShowDialog(win) == true) exeBox.Text = dlg.FileName;
        };
        save.Click += (_, _) =>
        {
            var folder = CleanGamePath(folderBox.Text);
            var exe = CleanGamePath(exeBox.Text);
            if (GamePathProblem(folder, exe) != null) return;
            ApplyGamePaths(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(exe));
            saved = true;
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();

        // Headline
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Background = Hex("#1C2A44"),
            BorderBrush = Hex("#2E384A"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock
            {
                Text = "", FontFamily = (FontFamily)FindResource("Font.Icons"), FontSize = 15, Foreground = Hex("#8DB4FF"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        });
        head.Children.Add(new TextBlock
        {
            Text = Localizer.T("Where is the game?"), FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Hex("#EEF2F8"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
        body.Children.Add(head);
        body.Children.Add(new TextBlock
        {
            Text = Localizer.T("Paste or browse to the game's folder and its exe. The launcher needs both before it can install or start a runner."),
            FontSize = 13, Foreground = Hex("#A9B3C4"), TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 0, 0, 18)
        });
        body.Children.Add(Label("Game folder"));
        body.Children.Add(Row(folderBox, folderBrowse));
        body.Children.Add(Label("Game exe"));
        body.Children.Add(Row(exeBox, exeBrowse));
        body.Children.Add(status);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        bar.Children.Add(save);
        bar.Children.Add(cancel);
        body.Children.Add(bar);
        win.Content = body;

        // An empty folder box with an exe already set: fill the folder in from it.
        if (CleanGamePath(folderBox.Text).Length == 0 && File.Exists(CleanGamePath(exeBox.Text)))
            folderBox.Text = Path.GetDirectoryName(CleanGamePath(exeBox.Text)) ?? "";
        Refresh();
        win.Loaded += (_, _) =>
        {
            var first = CleanGamePath(folderBox.Text).Length == 0 || !Directory.Exists(CleanGamePath(folderBox.Text)) ? folderBox : exeBox;
            first.Focus();
            first.SelectAll();
        };
        win.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.ShowDialog();
        return saved;
    }
}
