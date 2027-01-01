// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    // Other Runners shares one set of controls across all cards. Read each runner's
    // installation and process state when drawing the card or handling a click.
    private sealed record PageRunnerActions(
        Func<bool> IsInstalled,
        Func<bool> IsBusy,
        Func<bool> IsRunning,
        Func<string> GetExecutablePath,
        Func<string> GetVersionTag,
        Func<string, Task<UpdateStatus>> CheckInstalledVersionAsync,
        Action<bool> ShowStatus,
        Action Install,
        Func<Task> CheckForUpdatesAsync,
        RoutedEventHandler Play,
        Action<RunnerProfile> OpenSettings,
        RoutedEventHandler? Stop = null,
        string? ReleasesUrl = null)
    {
        public RunnerFolderActions? Folders { get; init; }
        public string? PlayLabel { get; init; }
        public string? ConsoleTip { get; init; }
        public string? InstallToolTip { get; init; }
        public StorageRequest? Uninstall { get; init; }
        /// <summary>False when OpenSettings shows something other than the runner's game settings.</summary>
        public bool HasGameSettings { get; init; } = true;
        /// <summary>For runners whose runtime files do not use the shared dialog (RunnerCapability.DirectRuntime).</summary>
        public Action? OpenRuntime { get; init; }
        /// <summary>Prepares the runner's folders and returns the variables its native launcher needs to use the same files.</summary>
        public Func<IReadOnlyDictionary<string, string?>>? NativeLauncherEnvironment { get; init; }

        public RunnerPrimaryAction GetPrimaryAction(bool installed, bool running)
        {
            if (running && Stop != null) return RunnerPrimaryAction.Stop;
            return installed ? RunnerPrimaryAction.Play : RunnerPrimaryAction.Install;
        }
    }

    private readonly Dictionary<string, PageRunnerActions> _pageRunnerActions;

    private PageRunnerActions? DedicatedActionsFor(RunnerProfile? profile) =>
        profile == null ? null : _pageRunnerActions.GetValueOrDefault(profile.Definition.Id);

    private PageRunnerActions GetPageRunnerActions(RunnerProfile profile) => _pageRunnerActions[profile.Definition.Id];

    private static readonly Dictionary<string, Func<MainWindow, PageRunnerActions>> DedicatedReleaseFactories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [RunnerIds.Darner] = window => window.DarnerActions(),
            [RunnerIds.FoxHound] = window => window.FoxHoundActions(),
            [RunnerIds.ReVictory] = window => window.ReVictoryActions(),
            [RunnerIds.MiniXs] = window => window.MiniXsActions(),
            [RunnerIds.Tequila] = window => window.TequilaActions(),
            [RunnerIds.Coroq] = window => window.CoroqActions(),
            [RunnerIds.WingVIn] = window => window.WingVInActions(),
            [RunnerIds.Suspect] = window => window.SuspectActions(),
            [RunnerIds.SuspectClassic] = window => window.SuspectClassicActions(),
        };

    internal static IEnumerable<string> DedicatedReleaseIds => DedicatedReleaseFactories.Keys;

    private Dictionary<string, PageRunnerActions> CreatePageRunnerActions()
    {
        var actions = new Dictionary<string, PageRunnerActions>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in _runnerRegistry.DedicatedProfiles)
        {
            var definition = profile.Definition;
            var page = DedicatedReleaseFactories[definition.Id](this);
            var needsFolders = definition.ExistingInstallation.Kind == ExistingInstallationKind.Folder;
            if (needsFolders != (page.Folders != null))
                throw new InvalidOperationException($"Folder actions do not match the definition for {definition.Id}.");
            actions.Add(definition.Id, page);
        }
        return actions;
    }

    private PageRunnerActions DarnerActions() => new(
        IsInstalled: () => DarnerInstalled,
        IsBusy: () => _darnerBusy,
        IsRunning: () => _darnerRunning,
        GetExecutablePath: () => DarnerExe,
        GetVersionTag: () => _config.DarnerTag,
        CheckInstalledVersionAsync: async tag =>
        {
            var exe = DarnerExe;
            var effectiveTag = tag;
            if (exe != "" && await DetectDarnerTagFromLogsAsync(exe) is { } detected)
            {
                effectiveTag = detected;
                if (!string.Equals(detected, tag, StringComparison.OrdinalIgnoreCase))
                    _ = Dispatcher.BeginInvoke(() => ApplyDetectedDarnerTag(detected, exe));
            }
            return RunnerUpdateCheck.CompareTags(effectiveTag, (await GetLatestDarnerAsync()).Tag);
        },
        ShowStatus: ShowDarnerStatus,
        Install: () => DarnerInstall_Click(this, new RoutedEventArgs()),
        CheckForUpdatesAsync: CheckDarnerAsync,
        Play: DarnerFramegen_Click,
        OpenSettings: _ => DarnerGameSettings_Click(this, new RoutedEventArgs()),
        Stop: DarnerStop_Click,
        ReleasesUrl: DarnerReleasesUrl)
    {
        Folders = DarnerFolderActions(),
        OpenRuntime = ShowDarnerRuntimeDialog,
        Uninstall = DarnerRemoval
    };

    private PageRunnerActions FoxHoundActions() => new(
        IsInstalled: () => FoxHoundInstalled,
        IsBusy: () => _foxBusy,
        IsRunning: () => false, // FoxHound owns its window.
        GetExecutablePath: () => FoxHoundExe,
        GetVersionTag: () => _config.FoxHoundTag,
        CheckInstalledVersionAsync: async tag => RunnerUpdateCheck.CompareTags(tag, (await GetLatestFoxHoundAsync()).Tag),
        ShowStatus: _ => RunnerColorLegendText.Text = FoxHoundStatus,
        Install: () => ShowInstallMenu(FoxHoundInstallMenu),
        CheckForUpdatesAsync: CheckFoxHoundAsync,
        Play: FoxHoundOpen_Click,
        OpenSettings: _ => FoxHoundSettings_Click(this, new RoutedEventArgs()),
        ReleasesUrl: FoxHoundPage)
    {
        Folders = FoxHoundFolderActions(),
        ConsoleTip = "Tip: once you are inside the game, press F1 to open the game's own settings menu (DLSS, frame generation, frame rate cap and more).",
        InstallToolTip = "Install last downloads the newest stable FoxHound. Install old lets you pick any release, experimental ones included.",
        Uninstall = new(RunnerIds.FoxHound, StorageTarget.Installation)
    };

    private PageRunnerActions ReVictoryActions() => new(
        IsInstalled: () => ReVIctoryInstalled,
        IsBusy: () => _reviBusy,
        IsRunning: () => _reviRunning,
        GetExecutablePath: () => ReVIctoryExe,
        GetVersionTag: () => _config.ReVIctoryTag,
        CheckInstalledVersionAsync: async tag => RunnerUpdateCheck.CompareTags(tag, (await GetLatestReVIctoryAsync()).Tag),
        ShowStatus: _ => RunnerColorLegendText.Text = ReVIctoryStatus,
        Install: () => ShowInstallMenu(ReVIctoryInstallMenu),
        CheckForUpdatesAsync: CheckReVIctoryAsync,
        Play: ReVIctoryPlay_Click,
        OpenSettings: ShowReVictorySettings,
        Stop: ReVIctoryStop_Click,
        ReleasesUrl: $"{ReVIctoryRepositoryUrl}/releases")
    {
        Folders = ReVictoryFolderActions(),
        HasGameSettings = false,
        InstallToolTip = "Install last downloads the newest victory.exe. Install old lets you pick any release.",
        Uninstall = ReVictoryRemoval
    };

    private PageRunnerActions MiniXsActions() => new(
        IsInstalled: () => MiniXsService.IsInstalled,
        IsBusy: () => _mxBusy || _mxRunning,
        IsRunning: () => false, // MiniXS has no Stop action.
        GetExecutablePath: () => MiniXsService.Exe,
        GetVersionTag: () => MiniXsService.LoadState().Tag ?? "",
        CheckInstalledVersionAsync: CheckMiniXsChannelAsync,
        ShowStatus: _ => BindMiniXsStatus(),
        Install: ShowMiniXsInstallMenu,
        CheckForUpdatesAsync: CheckMiniXsAsync,
        Play: MiniXsPlay_Click,
        // MiniXS launches the Game Executable chosen in the launcher settings.
        OpenSettings: _ => ShowGameSettings())
    {
        Folders = MiniXsFolderActions(),
        HasGameSettings = false,
        OpenRuntime = ShowMiniXsRuntimeDialog,
        PlayLabel = "▶  Play"
    };

    // The main button installs a missing runner. Once installed it starts the runner,
    // and switches to Stop Game for the two processes we control, Darner and ReVIctory.
    private void InvokePageRunnerPrimaryAction(RunnerProfile profile)
    {
        var actions = GetPageRunnerActions(profile);
        switch (actions.GetPrimaryAction(actions.IsInstalled(), actions.IsRunning()))
        {
            case RunnerPrimaryAction.Install: BeginPageRunnerInstall(profile); break;
            case RunnerPrimaryAction.Play: actions.Play(this, new RoutedEventArgs()); break;
            case RunnerPrimaryAction.Stop: actions.Stop?.Invoke(this, new RoutedEventArgs()); break;
        }
    }

    private string? NativeLauncherPath(RunnerProfile profile) => NativeLauncher.Find(profile.Definition.Id,
        DedicatedActionsFor(profile) is { } actions ? actions.GetExecutablePath() : RunnerService.ExePath(profile));

    private void ApplyNativeLauncherButton(RunnerProfile? profile, bool idle)
    {
        NativeLauncherButton.Visibility = profile != null && NativeLauncherPath(profile) != null
            ? Visibility.Visible : Visibility.Collapsed;
        NativeLauncherButton.IsEnabled = idle;
    }

    private void NativeLauncher_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } profile || RunnerOperationInProgress) return;
        var actions = DedicatedActionsFor(profile);
        if (actions != null && (actions.IsBusy() || actions.IsRunning())) return;
        try
        {
            if (NativeLauncherPath(profile) is not { } exe)
            {
                UpdatePageRunnerUi();   // The file was removed after the card was drawn.
                return;
            }
            var environment = actions == null
                ? LaunchService.FolderEnvironment(profile, _launchStore.Get(profile.Id), _config.GameFolder, _config.GameExe,
                    _runnerLogs.Get(profile.Id).Write)
                : actions.NativeLauncherEnvironment?.Invoke();
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            if (environment != null) LaunchOptionsService.Apply(start.Environment, environment);
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _runnerLogs.Get(profile.Id).Write("ERROR: Could not open the native launcher: " + ex.Message);
        }
    }

    private void BeginPageRunnerInstall(RunnerProfile profile)
    {
        // Suspect and Tequila download releases without needing a game path. Play still validates it.
        if (profile.Id is not (RunnerIds.Suspect or RunnerIds.SuspectClassic or RunnerIds.Tequila) && !RequireGamePaths()) return;
        // On first install the main button is visible. Later installs use the action
        // bar. A shortcut can select a card and request installation before WPF has
        // positioned either button. Wait for layout and recheck the selected card.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (SelectedProfile == profile) GetPageRunnerActions(profile).Install();
        });
    }

    private void ShowInstallMenu(Popup menu) => OpenInstallMenu(menu, InstallButton);


    private void ShowReVictorySettings(RunnerProfile profile)
    {
        // ReVIctory keeps its options in the card banner. A request from Home
        // must reveal the card before the gear menu has a visible anchor.
        if (!TryShowRunnerProfile(profile)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (SelectedProfile == profile && RunnerGearButton.IsVisible) ReVIctoryGearMenu.IsOpen = true;
        });
    }
}
