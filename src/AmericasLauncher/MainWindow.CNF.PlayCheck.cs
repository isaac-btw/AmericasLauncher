// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// What one Play of a CNF runner printed and did. Read when the script ends, to tell a game that never opened
/// (the script failed, or the game closed at once) from one that was played.
/// </summary>
internal sealed class CnfPlayWatch
{
    private const int Keep = 400;
    private readonly object _gate = new();
    private readonly List<string> _output = new();
    private readonly List<string> _errors = new();
    private int? _gameExitCode;

    public DateTime Started { get; } = DateTime.UtcNow;

    /// <summary>The game (bin\larp.exe) was seen running with a window.</summary>
    public volatile bool WindowSeen;

    /// <summary>The game (bin\larp.exe) was seen running.</summary>
    public volatile bool ProcessSeen;

    /// <summary>The game's own exit code, from the "exit N" line the script prints when the game has closed.</summary>
    public int? GameExitCode
    {
        get { lock (_gate) return _gameExitCode; }
        set { lock (_gate) _gameExitCode = value; }
    }

    public void AddOutput(string plain)
    {
        lock (_gate)
        {
            Add(_output, plain);
            // A PowerShell error record that reached the normal output still counts as an error.
            if (LooksLikeError(plain)) Add(_errors, plain);
        }
    }

    public void AddError(string plain)
    {
        lock (_gate)
        {
            // Warnings ("WARNING: options.ini: skipped ...") are not failures.
            if (plain.Length > 0 && !plain.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase)) Add(_errors, plain);
        }
    }

    public string[] Output { get { lock (_gate) return _output.ToArray(); } }
    public string[] Errors { get { lock (_gate) return _errors.ToArray(); } }

    private static void Add(List<string> list, string line)
    {
        list.Add(line);
        if (list.Count > Keep) list.RemoveAt(0);
    }

    private static bool LooksLikeError(string line) =>
        line.Contains("CategoryInfo", StringComparison.Ordinal)
        || line.Contains("FullyQualifiedErrorId", StringComparison.Ordinal)
        || line.Contains("is not recognized as an internal or external command", StringComparison.OrdinalIgnoreCase)
        || line.Contains("The system cannot find the", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Why a Play did not open the game, in words for the player, with the raw output for anyone helping.</summary>
internal sealed record CnfPlayFailure(string Title, string What, string Fix, string Details, string? LogFolder,
    string? ActionLabel = null, Action? Act = null);

public partial class MainWindow
{
    /// <summary>A game that ran this long counts as played, even when its window was never seen.</summary>
    private static readonly TimeSpan CnfPlayedAfter = TimeSpan.FromMinutes(2);

    /// <summary>A game window seen for at least this long means the game opened.</summary>
    private static readonly TimeSpan CnfOpenedAfter = TimeSpan.FromSeconds(30);

    /// <summary>Notes when the runner's bin\larp.exe runs and when it has a window, until the token is cancelled.</summary>
    private static void WatchCnfGameStart(string folder, CnfPlayWatch play, CancellationToken token) => _ = Task.Run(async () =>
    {
        try
        {
            while (!token.IsCancellationRequested && !play.WindowSeen)
            {
                await Task.Delay(1000, token);
                if (CnfGameRunning(folder, p => { if (p.MainWindowHandle != IntPtr.Zero) play.WindowSeen = true; }))
                    play.ProcessSeen = true;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* a process that went away while it was read */ }
    });

    /// <summary>
    /// Null when the game opened (or the script ended without a sign of trouble after the game had been played).
    /// Otherwise what went wrong: an error from the play script, a game that closed with an error code right after it
    /// started, or a script that ended before any game window appeared.
    /// </summary>
    private CnfPlayFailure? DiagnoseCnfPlay(CnfPlayWatch play, CnfRunner runner, string script, string folder, int? scriptCode)
    {
        var ran = DateTime.UtcNow - play.Started;
        var opened = (play.WindowSeen && ran >= CnfOpenedAfter) || ran >= CnfPlayedAfter;
        if (opened) return null;

        var errors = play.Errors;
        var code = play.GameExitCode ?? scriptCode;
        var badCode = code is int c && c != 0;
        if (errors.Length == 0 && !badCode && play.WindowSeen) return null;   // opened, and closed by the player

        var name = CnfDisplayName(runner);
        var message = CnfErrorMessage(errors);
        var playLog = CnfPlayLogTail(folder, play.Started);
        var all = string.Join("\n", errors) + "\n" + string.Join("\n", play.Output) + "\n" + playLog;
        bool Has(string text) => all.Contains(text, StringComparison.OrdinalIgnoreCase);

        string what, fix;
        string? actionLabel = null;
        Action? act = null;
        void OfferSetup()
        {
            actionLabel = "Run setup now";
            act = () => SpotRunCnfSetup(runner);
        }

        if (Has("no game-dir.txt"))
        {
            what = $"{name} does not know where the game is yet. Its setup (configure) has not been run, or it did not finish.";
            fix = "Run the setup now. It uses the game folder you set and asks its other questions in the log of the runner page.";
            OfferSetup();
        }
        else if (Has("no game at") || Has("game_scarlett_master.exe") && (Has("cannot find") || Has("does not exist")))
        {
            what = $"{name} looked for game_scarlett_master.exe in the game folder its setup saved, and it is not there.";
            fix = "If you moved or reinstalled the game, set the game path again (Settings), then run the setup so the runner saves the new folder.";
            OfferSetup();
        }
        else if (Has("frame_rate is 30, 40 or 60") || Has("stream_budget is default"))
        {
            what = $"options.ini in the {name} folder holds a value the runner does not accept.";
            fix = "Open Advanced build > Game Settings and choose the frame rate and stream budget again. Deleting options.ini also brings back the defaults.";
        }
        else if (Regex.IsMatch(all, @"larp\.exe", RegexOptions.IgnoreCase)
                 && (Has("cannot find") || Has("could not find") || Has("does not exist") || Has("not found")))
        {
            what = $"larp.exe, the program that runs the game, is missing from the {name} folder. Antivirus programs sometimes remove it.";
            fix = CnfAntivirusFix(folder);
        }
        else if (Has("virus") || Has("potentially unwanted") || Has("Access is denied") || Has("UnauthorizedAccess")
                 || code == unchecked((int)0xC0000022))
        {
            what = $"Windows or your antivirus blocked {name} from starting.";
            fix = CnfAntivirusFix(folder);
        }
        else if (Regex.Match(all, @"'([^']+)' is not recognized as an internal or external command", RegexOptions.IgnoreCase) is { Success: true } m)
        {
            what = $"Windows could not run \"{m.Groups[1].Value}\", a program the play script needs.";
            fix = "Install the runner again (Advanced build). If it keeps happening, check that Windows PowerShell is installed.";
        }
        else if (badCode && CnfExitCodeMeaning(code!.Value) is { } meaning)
        {
            (what, fix) = meaning;
        }
        else if (message != null)
        {
            what = "The play script stopped with an error before the game opened:\n" + message;
            fix = "The details below show the full error. Fixing what it names usually solves it; Copy details helps when you ask for help.";
        }
        else if (badCode)
        {
            what = $"The game closed right after it started, with code {CnfCodeText(code!.Value)}.";
            fix = "Update your graphics driver and try again. The details below and logs\\play.log show where it stopped.";
        }
        else
        {
            what = "The play script ended before the game window opened.";
            fix = "The details below show what the script printed.";
        }

        // The raw facts, for whoever helps.
        var details = new StringBuilder();
        details.AppendLine($"Runner:  {name}");
        details.AppendLine($"Script:  {script}");
        details.AppendLine($"Folder:  {folder}");
        details.AppendLine($"Ran for: {(int)ran.TotalSeconds} s");
        details.AppendLine("Game:    " + (play.WindowSeen ? "a window appeared" : play.ProcessSeen ? "larp.exe started, no window appeared" : "did not start"));
        if (play.GameExitCode is int g) details.AppendLine($"Game exit code: {CnfCodeText(g)}");
        else if (scriptCode is int s) details.AppendLine($"Script exit code: {CnfCodeText(s)}");
        if (message != null) details.AppendLine($"Error:   {message}");
        if (errors.Length > 0)
        {
            details.AppendLine().AppendLine("--- Error output ---");
            foreach (var line in errors.TakeLast(60)) details.AppendLine(line);
        }
        var output = play.Output.Where(l => l.Length > 0).TakeLast(40).ToArray();
        if (output.Length > 0)
        {
            details.AppendLine().AppendLine("--- Script output (last lines) ---");
            foreach (var line in output) details.AppendLine(line);
        }
        if (playLog.Length > 0) details.AppendLine().AppendLine("--- logs\\play.log (last lines) ---").Append(playLog);

        var logs = Path.Combine(folder, "logs");
        return new CnfPlayFailure($"{name} could not start the game", what, fix, details.ToString().TrimEnd(),
            Directory.Exists(logs) ? logs : null, actionLabel, act);
    }

    /// <summary>The first line of the error that says what went wrong (not PowerShell's "At ...", "+ ..." lines).</summary>
    private static string? CnfErrorMessage(string[] errors)
    {
        foreach (var raw in errors)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("At ", StringComparison.Ordinal) || line.StartsWith('+') || line.StartsWith('~')
                || line.StartsWith("CategoryInfo", StringComparison.Ordinal) || line.StartsWith("FullyQualifiedErrorId", StringComparison.Ordinal))
                continue;
            // Write-Error: "C:\...\launch.ps1 : the message"
            var m = Regex.Match(line, @"^[A-Za-z]:\\[^:]+\.ps1 : (.+)$");
            return m.Success ? m.Groups[1].Value : line;
        }
        return null;
    }

    /// <summary>The end of the runner's logs\play.log when this Play wrote it; empty otherwise.</summary>
    private static string CnfPlayLogTail(string folder, DateTime started)
    {
        try
        {
            var file = Path.Combine(folder, "logs", "play.log");
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < started.AddSeconds(-2)) return "";
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 256 * 1024) stream.Seek(-256 * 1024, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var lines = reader.ReadToEnd().Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).TakeLast(60);
            return string.Join(Environment.NewLine, lines.Select(l => TerminalText.StripControlSequences(l)));
        }
        catch (Exception) { return ""; }
    }

    private static string CnfAntivirusFix(string folder) =>
        File.Exists(Path.Combine(folder, "2b-Optional-Defender-Exclusion-RunAsAdmin.bat"))
            ? "Allow the runner folder in your antivirus. For Windows Defender, the runner folder has 2b-Optional-Defender-Exclusion-RunAsAdmin.bat (right-click, Run as administrator). Then click Update or Install again."
            : "Allow the runner folder in your antivirus, then click Update or Install again.";

    private static string CnfCodeText(int code) => code < 0 || code > 0xFFFF ? $"{code} (0x{code:X8})" : code.ToString();

    /// <summary>Windows and DirectX error codes a game often ends with, in plain words.</summary>
    private static (string What, string Fix)? CnfExitCodeMeaning(int code) => unchecked((uint)code) switch
    {
        0xC0000135 => ("Windows could not find a DLL the game needs (code 0xC0000135).",
            "Install the latest Microsoft Visual C++ Redistributable (x64) and update your graphics driver, then try again."),
        0xC0000142 => ("A DLL the game loads failed to start (code 0xC0000142).",
            "Install the latest Microsoft Visual C++ Redistributable (x64), restart Windows and try again."),
        0xC000007B => ("A program file of the game or the runner is damaged or the wrong type (code 0xC000007B).",
            "Install the runner again (Advanced build) and the Microsoft Visual C++ Redistributable (x64)."),
        0xC0000005 => ("The game crashed while it was starting (memory access error, code 0xC0000005).",
            "Update your graphics driver. If you added mods, take them out and try again. The details below show where it stopped."),
        0xC000001D => ("Your processor lacks an instruction the game needs (code 0xC000001D).",
            "This usually means the processor has no AVX2 support, and the game cannot run on it."),
        0xC0000409 => ("The game stopped itself after a fatal error (code 0xC0000409).",
            "Update your graphics driver and try again. The details below and logs\\play.log show the error."),
        0xC0000022 => ("Windows refused to start the game: access denied (code 0xC0000022).",
            "Allow the runner folder in your antivirus, then try again."),
        0x887A0004 => ("Your graphics card or driver does not support what the game needs (DirectX 12, code 0x887A0004).",
            "Update your graphics driver. The game needs a DirectX 12 graphics card."),
        0x887A0005 or 0x887A0006 or 0x887A0007 => ($"The graphics card stopped responding while the game started (code 0x{unchecked((uint)code):X8}).",
            "Update your graphics driver, and turn off any GPU overclock. Then try again."),
        0xC0000017 or 0x8007000E => ("The game ran out of memory while it was starting.",
            "Close other programs, and in Game Settings lower the stream budget. Then try again."),
        _ => null,
    };

    /// <summary>The CNF page with that runner, then its setup (configure) in the page's log, where its questions are answered.</summary>
    private void SpotRunCnfSetup(CnfRunner runner)
    {
        if (!RequireGamePaths()) return;
        if (!SpotCnfFree(runner)) return;
        OpenCnfSection(runner);
        _ = CnfConfigureAsync();
    }

    /// <summary>The error window of a Play that did not open the game: what happened, how to fix it, and the details.</summary>
    private void ShowCnfPlayFailure(CnfPlayFailure failure)
    {
        var win = NewDialog(Localizer.T("Play failed"), 760, 640);
        win.MinWidth = 560;
        win.MinHeight = 460;

        var root = new Grid { Margin = new Thickness(24, 22, 24, 20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Headline
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var badge = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Hex("#2A1417"),
            BorderBrush = Hex("#B33A3A"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock
            {
                Text = "\uE783", FontFamily = (FontFamily)FindResource("Font.Icons"), FontSize = 14, Foreground = Hex("#F07272"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        head.Children.Add(badge);
        head.Children.Add(new TextBlock
        {
            Text = Localizer.T(failure.Title), FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Hex("#F5A3A3"),
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(head);

        // What happened
        var what = new TextBlock
        {
            Text = Localizer.T(failure.What), FontSize = 14, Foreground = Hex("#EEF2F8"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(42, 0, 0, 14), LineHeight = 20
        };
        Grid.SetRow(what, 1);
        root.Children.Add(what);

        // How to fix it
        var fixBox = new Border
        {
            Background = Hex("#161C28"), BorderBrush = Hex("#2E384A"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 0, 0, 14)
        };
        var fixStack = new StackPanel();
        fixStack.Children.Add(new TextBlock
        {
            Text = Localizer.T("How to fix it"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Hex("#8F99AB"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        fixStack.Children.Add(new TextBlock
        {
            Text = Localizer.T(failure.Fix), FontSize = 13, Foreground = Hex("#C9D1DE"), TextWrapping = TextWrapping.Wrap, LineHeight = 19
        });
        fixBox.Child = fixStack;
        Grid.SetRow(fixBox, 2);
        root.Children.Add(fixBox);

        // Details (selectable, for copying)
        var detailsGrid = new Grid();
        detailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        detailsGrid.Children.Add(new TextBlock
        {
            Text = Localizer.T("Details"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Hex("#8F99AB"),
            Margin = new Thickness(0, 0, 0, 6)
        });
        var details = new TextBox
        {
            Text = failure.Details, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, AcceptsReturn = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Foreground = Hex("#C5CCD8"),
            Background = Hex("#0A0D13"), BorderBrush = Hex("#222A39"), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8), FlowDirection = FlowDirection.LeftToRight, VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 120
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(details, "PlayFailureDetails");
        Grid.SetRow(details, 1);
        detailsGrid.Children.Add(details);
        Grid.SetRow(detailsGrid, 3);
        root.Children.Add(detailsGrid);

        // Buttons
        var bar = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var copy = new Button { Content = Localizer.T("Copy details"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(failure.Title + Environment.NewLine + failure.What + Environment.NewLine + Environment.NewLine + failure.Details);
                copy.Content = Localizer.T("Copied");
            }
            catch (Exception) { copy.Content = Localizer.T("Could not copy"); }
        };
        left.Children.Add(copy);
        if (failure.LogFolder != null)
        {
            var logs = new Button { Content = Localizer.T("Open log folder"), Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 8, 16, 8) };
            logs.Click += (_, _) => OpenFolder(failure.LogFolder);
            left.Children.Add(logs);
        }
        bar.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(right, 2);
        if (failure.ActionLabel != null && failure.Act != null)
        {
            var act = new Button { Content = Localizer.T(failure.ActionLabel), Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0) };
            act.Click += (_, _) => { win.Close(); failure.Act(); };
            right.Children.Add(act);
        }
        var close = new Button
        {
            Content = Localizer.T("Close"), Style = (Style)FindResource(failure.Act != null ? "SecondaryButton" : "PatriotBlueButton"),
            Padding = new Thickness(20, 8, 20, 8), IsCancel = true, IsDefault = failure.Act == null
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(close, "PlayFailureClose");
        close.Click += (_, _) => win.Close();
        right.Children.Add(close);
        bar.Children.Add(right);
        Grid.SetRow(bar, 4);
        root.Children.Add(bar);

        win.Content = root;
        win.ShowDialog();
    }
}
