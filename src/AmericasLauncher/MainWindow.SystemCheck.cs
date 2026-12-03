// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Settings > System Check: shows what on this PC can hold the frame rate back (Resizable BAR, the PCIe link, GPU scheduling,
/// the power plan...) and copies a report, with the runner in use and the end of game.log, to paste into a GitHub issue.
/// </summary>
public partial class MainWindow
{
    private List<CheckItem>? _systemCheck;
    private bool _systemCheckRunning;

    private void SystemCheckExpander_Expanded(object sender, RoutedEventArgs e)
    {
        if (_systemCheck == null && !_systemCheckRunning) _ = RunSystemCheckAsync();
    }

    private void RunSystemCheck_Click(object sender, RoutedEventArgs e) => _ = RunSystemCheckAsync();

    private async Task RunSystemCheckAsync()
    {
        if (_systemCheckRunning) return;
        _systemCheckRunning = true;
        RunSystemCheckButton.IsEnabled = false;
        CopySystemReportButton.IsEnabled = false;
        SystemCheckStatus.Foreground = Brushes.LightSlateGray;
        SystemCheckStatus.Text = "Checking...";
        try
        {
            _systemCheck = await Task.Run(() => SystemCheckService.RunAsync());
            ShowSystemCheck(_systemCheck);
            var warnings = _systemCheck.Count(i => i.State == CheckState.Warn);
            SystemCheckStatus.Foreground = warnings > 0 ? new SolidColorBrush(Color.FromRgb(0xEA, 0xB3, 0x08)) : Brushes.LimeGreen;
            SystemCheckStatus.Text = warnings > 0 ? $"{warnings} thing(s) can slow the game down." : "Nothing found that slows the game down.";
        }
        catch (Exception ex)
        {
            SystemCheckStatus.Foreground = Brushes.IndianRed;
            SystemCheckStatus.Text = "The check failed: " + ex.Message;
        }
        finally
        {
            _systemCheckRunning = false;
            RunSystemCheckButton.IsEnabled = true;
            CopySystemReportButton.IsEnabled = _systemCheck != null;
        }
    }

    private void ShowSystemCheck(List<CheckItem> items)
    {
        SystemCheckList.Children.Clear();
        // Problems first, so they are not lost under the rows that are fine.
        foreach (var item in items.OrderBy(i => i.State == CheckState.Warn ? 0 : i.State == CheckState.Info ? 1 : 2))
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var dot = new Ellipse
            {
                Width = 9, Height = 9, Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                Fill = new SolidColorBrush(item.State switch
                {
                    CheckState.Warn => Color.FromRgb(0xEA, 0xB3, 0x08),
                    CheckState.Info => Color.FromRgb(0x60, 0xA5, 0xFA),
                    _ => Color.FromRgb(0x22, 0xC5, 0x5E),
                }),
            };
            var label = new TextBlock { Text = item.Label, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
            var right = new StackPanel();
            right.Children.Add(new TextBlock { Text = item.Value, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)), TextWrapping = TextWrapping.Wrap });
            if (item.Hint.Length > 0)
                right.Children.Add(new TextBlock { Text = item.Hint, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

            Grid.SetColumn(label, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(dot);
            grid.Children.Add(label);
            grid.Children.Add(right);
            SystemCheckList.Children.Add(grid);
        }
        if (Localizer.Translating) Localizer.ApplyAll();
    }

    private void CopySystemReport_Click(object sender, RoutedEventArgs e)
    {
        if (_systemCheck == null) return;
        try
        {
            Clipboard.SetText(BuildSystemReport(_systemCheck));
            SystemCheckStatus.Foreground = Brushes.LimeGreen;
            SystemCheckStatus.Text = "Report copied. Paste it into your GitHub issue.";
        }
        catch (Exception ex)
        {
            SystemCheckStatus.Foreground = Brushes.IndianRed;
            SystemCheckStatus.Text = "Could not copy: " + ex.Message;
        }
    }

    /// <summary>The report in English Markdown (for GitHub), with the user's own folder hidden in every path.</summary>
    private string BuildSystemReport(List<CheckItem> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine("### Americas Launcher system check");
        sb.AppendLine();
        sb.AppendLine($"- Launcher: v{LauncherUpdateService.CurrentVersionString}");

        var runner = _profiles.FirstOrDefault(p => string.Equals(p.Id, _config.SelectedRunnerId, StringComparison.OrdinalIgnoreCase));
        if (runner != null)
        {
            _config.InstalledVersions.TryGetValue(runner.Id, out var commit);
            _config.RunnerGpu.TryGetValue(runner.Id, out var gpu);
            _config.ConsoleMode.TryGetValue(runner.Id, out var console);
            sb.AppendLine($"- Selected runner: {runner.Name} ({runner.Id})" +
                          $", source {(string.IsNullOrEmpty(commit) ? "not installed" : commit)}" +
                          $", GPU preset {(string.IsNullOrEmpty(gpu) ? "off" : gpu)}" +
                          $", console {(string.IsNullOrEmpty(console) ? "off" : console)}" +
                          $", recommended settings {(_config.UseRecommended ? "on" : "off")}");
        }
        if (!string.IsNullOrEmpty(_config.NvidiaTag)) sb.AppendLine($"- Darner: release {_config.NvidiaTag}");
        if (!string.IsNullOrEmpty(_config.FoxHoundTag)) sb.AppendLine($"- FoxHound: release {_config.FoxHoundTag}");
        if (!string.IsNullOrEmpty(_config.LeilaTag)) sb.AppendLine($"- Leila: release {_config.LeilaTag}");

        sb.AppendLine();
        sb.AppendLine("| | Check | Result |");
        sb.AppendLine("|---|---|---|");
        foreach (var i in items)
            sb.AppendLine($"| {(i.State == CheckState.Warn ? "⚠️" : i.State == CheckState.Info ? "ℹ️" : "✅")} | {Cell(i.Label)} | {Cell(i.Value)} |");

        var warnings = items.Where(i => i.State == CheckState.Warn && i.Hint.Length > 0).ToList();
        if (warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Can slow the game down:**");
            foreach (var w in warnings) sb.AppendLine($"- **{w.Label}:** {w.Hint}");
        }

        var tail = GameLogTail(40);
        if (tail.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("<details><summary>Last lines of game.log</summary>");
            sb.AppendLine();
            sb.AppendLine("```");
            sb.AppendLine(tail);
            sb.AppendLine("```");
            sb.AppendLine("</details>");
        }
        return HideUserFolder(sb.ToString());

        static string Cell(string s) => s.Replace("|", "\\|");
    }

    private static string GameLogTail(int lines)
    {
        try
        {
            if (!File.Exists(LaunchService.GameLogPath)) return "";
            using var fs = new FileStream(LaunchService.GameLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            var all = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray();
            return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return ""; }
    }

    /// <summary>C:\Users\name\... -> %USERPROFILE%\... : the report goes into a public issue.</summary>
    private static string HideUserFolder(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 3)
        {
            text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
                       .Replace(profile.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }
        var user = Environment.UserName;
        if (user.Length > 2) text = text.Replace("\\" + user + "\\", "\\%USERNAME%\\", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
