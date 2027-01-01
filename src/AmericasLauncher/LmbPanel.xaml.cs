// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>The Larp Based panel for Larp More Better (LMB): its actions, the Series switch.</summary>
public partial class LmbPanel : UserControl
{
    private readonly Func<string> _gameFolder;
    private readonly Func<string> _gameExe;
    private readonly Func<RunnerLaunchOptions?>? _getLaunchOptions;
    private readonly HttpClient _http;
    private readonly Func<List<LmbService.Release>, LmbService.Package?> _pickVersion;
    private readonly RunnerLog _log;
    private bool _busy;
    /// <summary>The selected console: "S", "X", "PS5P", "LOW8" or "HEPC" (the file lmb-series.txt).</summary>
    private string _selection = "S";

    /// <summary>Raised when the installed state or version changes, so the card can update.</summary>
    public event Action? StateChanged;

    public bool IsBusy => _busy;
    internal Func<bool>? ConfirmInstallLocation { get; set; }

    internal LmbPanel(ImageSource? cover, Func<string> gameFolder, Func<string> gameExe, HttpClient http,
        Func<List<LmbService.Release>, LmbService.Package?> pickVersion, RunnerLog log,
        Func<RunnerLaunchOptions?>? getLaunchOptions = null)
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) InstallMenu.IsOpen = false; };
        ActionsMenu.SetActions(RunnerIds.Lmb, null, () => RuntimeRequested?.Invoke(), () => ShortcutRequested?.Invoke(_selection));
        _log = log;
        _gameFolder = gameFolder;
        _gameExe = gameExe;
        _getLaunchOptions = getLaunchOptions;
        _http = http;
        _pickVersion = pickVersion;

        if (cover != null) MainWindow.AddKeyArt(Banner, BannerText, cover);

        _selection = LmbSelection();
        ThumbOffset.X = SlotOffset(_selection);
        ApplyConsole(_selection);

        ShowState();
        _ = RefreshLatestAsync();
        if (log.IsEmpty)
            Say(LmbService.IsInstalled
                ? "Ready. Launch Game starts the selected console."
                : "Not installed yet. Press Install to download Larp More Better.");
    }

    private static string SeriesFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmericasLauncher", "lmb-series.txt");

    internal static string LmbSelection()
    {
        try
        {
            var v = File.Exists(SeriesFile) ? File.ReadAllText(SeriesFile).Trim() : "";
            return v is "X" or "PS5P" or "LOW8" or "HEPC" ? v : "S";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "S"; }
    }

    /// <summary>The thumb's position: five slots, 100 px each.</summary>
    private static double SlotOffset(string selection) => selection switch
    {
        "X" => 100,
        "PS5P" => 200,
        "LOW8" => 300,
        "HEPC" => 400,
        _ => 0
    };

    /// <summary>The preset name larp-launcher.exe takes after --profile.</summary>
    internal static string ProfileFor(string selection) => selection switch
    {
        "X" => "Series X",
        "PS5P" => "PS5 Pro",
        "LOW8" => "Low-Spec 8GB",
        "HEPC" => "High-End PC",
        _ => "Series S"
    };

    internal static string LabelFor(string selection) => ProfileFor(selection);

    private static void LmbSaveSelection(string selection)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SeriesFile)!);
            File.WriteAllText(SeriesFile, selection);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Say(string line) => _log.Write(line);

    private void ShowState()
    {
        var installed = LmbService.InstalledVersion();
        var latest = LmbService.LatestVersion;
        string text, key;
        if (installed == null) { text = "Not installed"; key = "Text.Heading"; }
        else if (latest == null) { text = $"Installed: v{installed}"; key = "Text.Heading"; }
        else if (latest == installed) { text = $"Up to date (v{installed})"; key = "Status.Success"; }
        else { text = $"Update available: v{latest}"; key = "Status.Warning"; }
        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, key);
        StatusDot.Visibility = installed == null ? Visibility.Collapsed : Visibility.Visible;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);

        VersionText.Text = installed == null ? "Version: -" : $"Version: v{installed}";
        PathText.Text = LmbService.Root;
        PathText.ToolTip = LmbService.Root;
        ManageButton.Visibility = installed == null ? Visibility.Collapsed : Visibility.Visible;
        // The same check as Launch_Click. A copied folder can have the files without the version file.
        var canPlay = LmbService.IsInstalled;
        InstallButton.Content = MainWindow.InstallLabel(canPlay);
        InstallButton.Visibility = canPlay ? Visibility.Visible : Visibility.Collapsed;   // not installed: the main button installs
        LaunchButton.Content = canPlay ? "▶  Launch Game" : MainWindow.InstallLabel(installed: false);
        LaunchButton.ContentTemplate = canPlay ? null : (DataTemplate)FindResource("MenuLabelContent");
        NativeLauncherButton.Visibility = File.Exists(LmbService.LauncherExe) ? Visibility.Visible : Visibility.Collapsed;
        StateChanged?.Invoke();
    }

    /// <summary>Looks up the newest release once so the status line and the card can show an update.</summary>
    public async Task RefreshLatestAsync()
    {
        try { await LmbService.ListAsync(_http); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return;
        }
        ShowState();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ActionsMenu.RuntimeEnabled = LaunchButton.IsEnabled = CheckButton.IsEnabled = InstallButton.IsEnabled = NativeLauncherButton.IsEnabled = !busy;
        InstallLastButton.IsEnabled = InstallPickButton.IsEnabled = !busy;
    }

    private async Task Run(Func<Task> work)
    {
        if (_busy) return;
        SetBusy(true);
        try { await work(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Say("Failed: " + ex.Message);
            LocBox.Show(ex.Message, BuiltInRunners.Lmb.Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            ShowState();
        }
    }

    /// <summary>Installs one release, then writes the game folder into lmb.toml for Launch Game.</summary>
    private async Task Install(LmbService.Package release)
    {
        var firstInstall = !LmbService.IsInstalled;
        Say(release.From == null ? $"Installing v{release.Version}..." : $"Updating to v{release.Version} with the drop-in from v{release.From}...");
        await LmbService.InstallAsync(_http, release, Say);
        SyncGameDir();
        Say($"Installed v{release.Version}. Pick a preset, then Launch Game.");

        // The Runtime window opens after a first install, and once for 0.8.0 (new or updated), never on later updates.
        var oneTime = Path.Combine(LmbService.Root, "runtime-opened-0.8.0.txt");
        var openOnce = release.Version == "0.8.0" && !File.Exists(oneTime);
        if (firstInstall || openOnce)
        {
            if (openOnce) File.WriteAllText(oneTime, release.Version);
            RuntimeRequested?.Invoke();
        }
    }

    /// <summary>
    /// Writes LMB's game_dir into lmb.toml: the folder that holds the Game Exe, so Launch Game finds the game after a
    /// fresh install and after every update even when the Game Folder is its parent. Nothing is written when neither
    /// setting gives an existing folder.
    /// </summary>
    private void SyncGameDir()
    {
        var folder = LmbGameDir.Resolve(_gameFolder(), _gameExe());
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            Say("Set the game folder in Settings, then install again so Launch Game can find the game.");
            return;
        }
        LmbToml.WriteGameDir(folder);
    }

    /// <summary>Set by the window: moves the whole LMB folder.</summary>
    internal Action? MoveFolderRequested { get; set; }

    /// <summary>Shows the folder and install state again.</summary>
    internal void Refresh() => ShowState();

    private void Manage_Click(object sender, RoutedEventArgs e)
    {
        ManageMenu.PlacementTarget = ManageButton;
        ManageMenu.IsOpen = true;
    }

    private void MoveFolder_Click(object sender, RoutedEventArgs e)
    {
        ManageMenu.IsOpen = false;
        if (!_busy) MoveFolderRequested?.Invoke();
    }

    private void SeriesS_Click(object sender, RoutedEventArgs e) => SetSelection("S");

    private void SeriesX_Click(object sender, RoutedEventArgs e) => SetSelection("X");

    private void Ps5Pro_Click(object sender, RoutedEventArgs e) => SetSelection("PS5P");

    private void LowSpec_Click(object sender, RoutedEventArgs e) => SetSelection("LOW8");

    private void HighEndPc_Click(object sender, RoutedEventArgs e) => SetSelection("HEPC");

    private void SetSelection(string selection)
    {
        _selection = selection;
        ThumbOffset.X = SlotOffset(selection);
        ApplyConsole(selection);
        LmbSaveSelection(selection);
    }

    /// <summary>Colours the five presets: the selected one stays white on the red thumb, the rest use the
    /// theme's secondary text, so they stay readable in the light theme (as Vodka's console switch).</summary>
    private void ApplyConsole(string selection)
    {
        SeriesSButton.SetResourceReference(Control.ForegroundProperty, selection == "S" ? "Text.OnAccent" : "Text.Secondary");
        SeriesXButton.SetResourceReference(Control.ForegroundProperty, selection == "X" ? "Text.OnAccent" : "Text.Secondary");
        Ps5ProButton.SetResourceReference(Control.ForegroundProperty, selection == "PS5P" ? "Text.OnAccent" : "Text.Secondary");
        LowSpecButton.SetResourceReference(Control.ForegroundProperty, selection == "LOW8" ? "Text.OnAccent" : "Text.Secondary");
        HighEndPcButton.SetResourceReference(Control.ForegroundProperty, selection == "HEPC" ? "Text.OnAccent" : "Text.Secondary");
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (!LmbService.IsInstalled) { Install_Click(sender, e); return; }
        _ = Run(async () =>
        {
            Say("Launching " + LabelFor(_selection) + "...");
            var options = _getLaunchOptions?.Invoke();
            var code = await LmbService.PlayAsync(ProfileFor(_selection), Say, "The game has closed.", options?.Env, options?.ExtraArgs);
            Say(code == 0 ? "Launch finished." : $"Launch ended with exit code {code}.");
        });
    }

    /// <summary>Raised when Shortcut is pressed, with the console the panel shows; the window creates the shortcut.</summary>
    public event Action<string>? ShortcutRequested;

    /// <summary>Raised when Runtime is pressed; the window shows the runtime files dialog.</summary>
    public event Action? RuntimeRequested;

    /// <summary>The newest release: the drop-in over the installed version when there is one, else the full zip.</summary>
    private Task InstallLatest(LmbService.Release release)
    {
        var drop = LmbService.DropinFor(release, LmbService.InstalledVersion());
        return Install(drop != null ? LmbService.Package.Of(drop) : LmbService.Package.Full(release));
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (!LmbService.IsInstalled && ConfirmInstallLocation?.Invoke() == false) return;
        InstallMenu.PlacementTarget = LmbService.IsInstalled ? InstallButton : LaunchButton;
        InstallMenu.IsOpen = true;
    }

    private void InstallLast_Click(object sender, RoutedEventArgs e)
    {
        InstallMenu.IsOpen = false;
        _ = Run(async () =>
        {
            var releases = await LmbService.ListAsync(_http);
            if (releases.Count == 0) throw new InvalidOperationException("No release was found.");
            await InstallLatest(releases[0]);
        });
    }

    private void InstallPick_Click(object sender, RoutedEventArgs e)
    {
        InstallMenu.IsOpen = false;
        _ = Run(async () =>
        {
            var releases = await LmbService.ListAsync(_http);
            if (releases.Count == 0) throw new InvalidOperationException("No release was found.");
            var picked = _pickVersion(releases);
            if (picked != null) await Install(picked);
        });
    }

    private void Check_Click(object sender, RoutedEventArgs e) => _ = Run(async () =>
    {
        var releases = await LmbService.ListAsync(_http);
        if (releases.Count == 0) throw new InvalidOperationException("No release was found.");
        var latest = releases[0];
        var installed = LmbService.InstalledVersion();
        if (installed == latest.Version)
        {
            Say($"Up to date (v{installed}).");
            return;
        }
        var question = installed == null
            ? $"Larp More Better is not installed. Install v{latest.Version} now?"
            : $"A newer version is available: v{latest.Version} (installed: v{installed}). Install it now?";
        if (LocBox.Show(question, BuiltInRunners.Lmb.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await InstallLatest(latest);
        else Say($"Latest is v{latest.Version}.");
    });

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(LmbService.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LmbService.Root}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Say("Could not open the folder: " + ex.Message);
        }
    }

    private void NativeLauncher_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(LmbService.LauncherExe) { WorkingDirectory = LmbService.Root, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Say("Could not open the native launcher: " + ex.Message);
        }
    }

    private void Github_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(LmbService.PageUrl);

    /// <summary>Raised when Game Settings is pressed; the window owns the settings dialog.</summary>

}
