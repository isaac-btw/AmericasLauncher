// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Leila (github.com/tshadofr/Leila): a prebuilt runner. Version management downloads leila.exe
/// from its GitHub releases into a folder the user picks; Launch starts leila.exe and nothing else (Leila sets up its
/// own game folder and settings). Nothing is built, and it has no page of its own.
/// </summary>
public partial class MainWindow
{
    private const string LeilaId = "leila";
    private const string LeilaExeName = "leila.exe";

    private bool _leilaBusy;

    private static bool IsLeila(RunnerProfile p) => string.Equals(p.Id, LeilaId, StringComparison.OrdinalIgnoreCase);

    private string LeilaExe => string.IsNullOrWhiteSpace(_config.LeilaFolder) ? "" : ReleaseExecutable(RunnerDistribution.Leila, _config.LeilaFolder, LeilaExeName);
    private bool LeilaInstalled => LeilaExe != "" && File.Exists(LeilaExe);

    /// <summary>Installed: Leila by its leila.exe in the chosen folder; every other runner by its own check.</summary>
    private bool RunnerInstalled(RunnerProfile p) => IsLeila(p) ? LeilaInstalled : _runners.IsInstalled(p);

    /// <summary>Leila shows version management in place of source download/build controls.</summary>
    private void UpdateLeilaButtons()
    {
        if (LeilaInstallLastButton == null) return;
        var leila = Selected is { } p && IsLeila(p);
        InstallButton.Visibility = leila ? Visibility.Collapsed : Visibility.Visible;
        UpdateSourceButton.Visibility = !leila && _config.ReviewBeforeBuild ? Visibility.Visible : Visibility.Collapsed;
        LeilaInstallLastButton.Visibility = leila ? Visibility.Visible : Visibility.Collapsed;
        LeilaInstallOldButton.Visibility = leila ? Visibility.Visible : Visibility.Collapsed;
        var idle = !_leilaBusy && _launchCts == null;
        LeilaInstallLastButton.IsEnabled = idle;
        LeilaInstallOldButton.IsEnabled = idle;
    }

    private async void LeilaInstallLast_Click(object sender, RoutedEventArgs e) => await ShowRunnerReleasesAsync(RunnerDistribution.Leila);
    private async void LeilaInstallOld_Click(object sender, RoutedEventArgs e) => await ShowRunnerReleasesAsync(RunnerDistribution.Leila);

    /// <summary>Launch for Leila: starts leila.exe with no arguments. Leila itself handles the rest.</summary>
    private void LaunchLeila(RunnerProfile profile)
    {
        var cts = new CancellationTokenSource();
        _launchCts = cts;
        _launchProfile = profile;
        SetLaunchUi(true);
        try
        {
            var process = Process.Start(new ProcessStartInfo(LeilaExe)
            {
                WorkingDirectory = _config.LeilaFolder,
                UseShellExecute = false
            }) ?? throw new InvalidOperationException("leila.exe did not start");
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                try { Dispatcher.Invoke(() => EndLaunch(cts)); }
                catch { /* the window is closing */ }
            };
            _runningProcess = process;
            Log("Started leila.exe.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
            EndLaunch(cts);
        }
    }
}
