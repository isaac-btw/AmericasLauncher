// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>What the menu beside Play holds for each runner, and the shared label of the Install buttons.</summary>
public partial class MainWindow
{
    private void ApplyRunnerMenu(RunnerProfile? profile, bool runtimeEnabled)
    {
        LaunchRunnerMenu.Visibility = profile == null ? Visibility.Collapsed : Visibility.Visible;
        if (profile == null) return;
        LaunchRunnerMenu.SetActions(profile.Id, GameSettingsAction(profile), RuntimeAction(profile), CreateSelectedRunnerShortcut);
        LaunchRunnerMenu.RuntimeEnabled = runtimeEnabled;
    }

    private Action? GameSettingsAction(RunnerProfile profile)
    {
        if (DedicatedActionsFor(profile) is { } actions)
            return actions.HasGameSettings ? () => actions.OpenSettings(profile) : null;
        if (IsBogdy(profile)) return ShowBogdyGameSettings;
        return profile.Supports(RunnerCapability.VodkaSettings) ? ShowVodkaGameSettings : null;
    }

    private Action? RuntimeAction(RunnerProfile profile)
    {
        if (DedicatedActionsFor(profile)?.OpenRuntime is { } open) return open;
        // Bogdy installs its runtimes from the Runtime page.
        return profile.Supports(RunnerCapability.DirectRuntime) && !IsBogdy(profile) ? () => ShowDirectRuntime(profile) : null;
    }

    /// <summary>Marks Runtime while the selected runner still needs files from it.</summary>
    private void UpdateRuntimeNotice(RunnerProfile? profile)
    {
        string? notice = null;
        if (IsMiniXs(profile))
            notice = _mxReady ? null : "Direct3D Agility SDK is missing. Download it in Runtime to enable Play.";
        else if (profile != null && !IsBogdy(profile) && profile.Supports(RunnerCapability.DirectRuntime))
        {
            var seenSuspect = profile.Definition.Id == RunnerIds.Suspect && _config.SeenNewTags.Contains("runtime:suspect");
            if (!seenSuspect && !(VodkaOutputDir(profile) is { } dir && VodkaRuntimes.Any(r => RuntimeInstalled(dir, r))))
                notice = "Before you start the game, press Runtime and download the required files.";
        }
        LaunchRunnerMenu.SetRuntimeNotice(notice);
    }

    /// <summary>
    /// Until a runner is installed, its main button installs it and the smaller Install button stays hidden. Two cases
    /// keep the smaller buttons: Review Before Build needs two steps (Update Source, Build), and a custom runner with
    /// ready-made releases has two ways to install.
    /// </summary>
    internal static bool MainButtonInstalls(bool installed, bool linked, InstallationKind method, bool reviewBeforeBuild, bool offersReleaseToo) =>
        !installed && !linked && !(method.RequiresBuild() && (reviewBeforeBuild || offersReleaseToo));

    private bool MainButtonInstalls(RunnerProfile profile) => MainButtonInstalls(RunnerInstalled(profile),
        RunnerService.LinkedExe(profile) != null, profile.Definition.DefaultInstallationMethod, _config.ReviewBeforeBuild, CustomHasReleases(profile));

    /// <summary>The main button and the smaller Install button of a runner without a dedicated card.</summary>
    private void ApplyPrimaryAction(RunnerProfile? profile)
    {
        var install = profile != null && MainButtonInstalls(profile);
        // A plain source build starts at once. Every other method opens a menu first.
        if (_launchCts == null)
            SetLaunchButtonAction(install ? RunnerPrimaryAction.Install : RunnerPrimaryAction.Play,
                installMenu: profile?.Definition.DefaultInstallationMethod != InstallationKind.GitSource);
        LaunchButton.IsEnabled = install && _launchCts == null ? CanInstall(profile) : LaunchButtonEnabled(profile);
        InstallButton.Visibility = install || (profile != null && RunnerService.LinkedExe(profile) != null)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool CanInstall(RunnerProfile? profile) => !RunnerOperationInProgress && profile != null
        && profile.HealthState != RunnerHealthState.Broken && !IsMissingCustomUrl(profile);

    private Popup? _openInstallMenu;

    /// <summary>
    /// Opens a runner's install menu at its own button, or at the main button while that one installs.
    /// UpdateRunnerView closes it with the card: its entries would install the previous runner.
    /// </summary>
    private void OpenInstallMenu(Popup menu, Button button, Button? mainButton = null)
    {
        CloseInstallMenu();
        _openInstallMenu = menu;
        menu.PlacementTarget = button.IsVisible ? button : mainButton ?? LaunchButton;
        menu.IsOpen = true;
    }

    private void CloseInstallMenu()
    {
        if (_openInstallMenu != null) _openInstallMenu.IsOpen = false;
        _openInstallMenu = null;
    }

    /// <summary>The label of every button that installs a ready-made release. Source builds keep their own labels.</summary>
    internal static string InstallLabel(bool installed) => installed ? "Reinstall ▾" : "Install ▾";
}
