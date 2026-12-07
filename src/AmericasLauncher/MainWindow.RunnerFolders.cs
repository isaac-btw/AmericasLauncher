// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// "Open folder" beside Play: opens the install folder of a runner (its exe, configs and mods)
/// in File Explorer, or explains that there is nothing to open yet.
/// </summary>
public partial class MainWindow
{
    private void OpenRunnerFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            LocBox.Show("This runner is not installed yet, so there is no folder to open.",
                "Open folder", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        OpenFolder(folder);
    }

    /// <summary>Leila keeps its own folder; every other runner on the Launch page is built in the runners root.</summary>
    private string SelectedRunnerFolder => Selected is { } profile
        ? (IsLeila(profile) ? _config.LeilaFolder : RunnerService.SourceDir(profile))
        : "";

    private void LaunchOpenFolder_Click(object sender, RoutedEventArgs e) => OpenRunnerFolder(SelectedRunnerFolder);

    private void NvidiaOpenFolder_Click(object sender, RoutedEventArgs e) => OpenRunnerFolder(_config.NvidiaFolder);

    private void ReVIctoryOpenFolder_Click(object sender, RoutedEventArgs e) => OpenRunnerFolder(_config.ReVIctoryFolder);

    private void FoxHoundOpenFolder_Click(object sender, RoutedEventArgs e) => OpenRunnerFolder(FoxHoundRoot);

    private void CnfOpenFolder_Click(object sender, RoutedEventArgs e) => OpenRunnerFolder(CnfFolderPath);
}
