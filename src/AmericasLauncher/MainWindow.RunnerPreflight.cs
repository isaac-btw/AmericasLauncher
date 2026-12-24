// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// "Check setup" beside Play: a read-only look at the runner, the game paths and the save folder (Services\RunnerPreflight.cs).
public partial class MainWindow
{
    private static bool OffersSetupCheck(RunnerProfile? profile) =>
        profile != null && profile.Supports(RunnerCapability.RequiresD3D12) && !IsBogdy(profile);

    private void SetupCheck_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is { } profile && OffersSetupCheck(profile)) ShowSetupCheckDialog(profile);
    }

    private Task<IReadOnlyList<PreflightItem>> RunSetupCheckAsync(RunnerProfile profile)
    {
        // Read everything the launch would use on this thread; the disk is only looked at off it.
        var runnerExe = RunnerService.ExePath(profile);
        var d3d12 = profile.Supports(RunnerCapability.RequiresD3D12) ? VodkaRuntimes.First(r => r.Key == "D3D12").Marker : null;
        var saveFolder = RedirectedVodkaRoot(profile) ?? VodkaDataHome(profile);
        var (folder, exe, name) = (_config.GameFolder, _config.GameExe, profile.DisplayName);
        return Task.Run(() => RunnerPreflight.Check(name, runnerExe, d3d12, folder, exe, saveFolder));
    }

    private void ShowSetupCheckDialog(RunnerProfile profile)
    {
        var log = _runnerLogs.WriterFor(profile.Id);
        var win = NewDialog("Check setup - " + profile.DisplayName, 720, 560);
        var summary = Txt("Checking...", 14, "Text.Heading");
        var rows = new StackPanel();
        var again = new Button { Content = "Check again", Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Close", Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(16, 8, 16, 8), IsDefault = true, IsCancel = true };
        close.Click += (_, _) => win.Close();

        async Task RunAsync()
        {
            again.IsEnabled = false;
            summary.Text = Localizer.T("Checking...");
            rows.Children.Clear();
            IReadOnlyList<PreflightItem> items;
            try { items = await RunSetupCheckAsync(profile); }
            catch (Exception ex)
            {
                summary.Text = Localizer.T("The check could not finish: ") + ex.Message;
                again.IsEnabled = true;
                return;
            }
            var problems = items.Count(i => !i.Ok);
            summary.Text = Localizer.T(problems == 0
                ? "Everything Play needs is in place. If the game still closes, the cause is in the runner or the game: see its log."
                : problems == 1 ? "1 item needs attention before Play." : $"{problems} items need attention before Play.");
            log(problems == 0 ? "Setup check: everything Play needs is in place." : $"Setup check: {problems} item(s) need attention.");
            foreach (var item in items)
            {
                rows.Children.Add(SetupCheckRow(item));
                if (!item.Ok) log($"[!!] {item.Name}: {item.Path} - {item.Fix}");
            }
            again.IsEnabled = true;
        }

        again.Click += async (_, _) => await RunAsync();
        win.Content = DialogLayout(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Children =
                {
                    summary,
                    Txt("Nothing is changed: the launcher only looks at these files and folders. Nothing is written, moved or downloaded."),
                    rows
                }
            }
        }, again, close);
        win.Loaded += async (_, _) => await RunAsync();
        win.ShowDialog();
    }

    private static UIElement SetupCheckRow(PreflightItem item)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var mark = new TextBlock
        {
            Text = item.Ok ? "\uE73E" : "\uE783", FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 16,
            Foreground = Themed(item.Ok ? "Status.Success" : "Status.DangerText"), Margin = new Thickness(0, 2, 0, 0)
        };
        grid.Children.Add(mark);
        var text = new StackPanel();
        text.Children.Add(Txt(Localizer.T(item.Name), 14, "Text.Heading"));
        // The path can be selected and copied into a report or Explorer.
        text.Children.Add(new TextBox
        {
            Text = item.Path, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent,
            Foreground = Themed("Text.BodyMuted"), TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight,
            Margin = new Thickness(0, -6, 0, 4), Padding = new Thickness(0)
        });
        if (item.Fix != null) text.Children.Add(Txt(Localizer.T(item.Fix), 13, "Text.Body"));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }
}
