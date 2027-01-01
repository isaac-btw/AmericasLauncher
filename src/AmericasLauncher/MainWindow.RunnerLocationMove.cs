// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _runnerLocationMoving;

    // Dedicated packages and profile installations have their own roots.
    // Single-file runners and shared folders use their existing move actions.
    private static bool CanMoveLocation(RunnerLocationTarget target) =>
        (target.Key is RunnerIds.Bogdy or RunnerInstallPaths.BogdyNvidiaKey or RunnerIds.Suspect or RunnerIds.Coroq or RunnerIds.WingVIn or RunnerIds.Mandy or RunnerIds.Tequila
            || (target.Repository is { Length: > 0 } || target.ReleaseRepository is { Length: > 0 })
                && target.Key != RunnerIds.Vodka)
        && RunnerDirectoryDiscovery.Matches(target.Folder, target);

    private async Task<bool> MoveSelectedRunnerLocation(RunnerCard card, RunnerLocationTarget target, bool sharedParent = false)
    {
        if (!CanChangeInstall() || !CanMoveLocation(target)) return false;
        if (card.Profile is { } profile && RunnerService.LinkedExe(profile) != null)
        {
            LocBox.Show("Unlink the external executable before moving this installation.", card.Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        var source = Path.GetFullPath(target.Folder);
        var picked = PickFolder("Choose an empty folder for " + card.Title, Path.GetDirectoryName(source) ?? source);
        if (picked == null || !CanChangeInstall()) return false;
        try
        {
            var destination = ResolveRunnerLocationSelection(Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked)), target, sharedParent);
            if (destination == null || source.Equals(destination, StringComparison.OrdinalIgnoreCase)) return false;
            FolderTransfer.CheckPath(source);
            FolderTransfer.CheckPath(destination);
            if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
                throw new IOException("Choose an empty destination folder.");
            if (LocationsOverlap(source, null, destination, null))
                throw new IOException("Choose a folder outside the current installation.");
            if (Path.IsPathFullyQualified(_config.GameFolder) &&
                (LocationsOverlap(source, null, _config.GameFolder, null) || LocationsOverlap(destination, null, _config.GameFolder, null)))
                throw new IOException("The runner must be separate from the game folder.");
            foreach (var otherCard in _runnerRegistry.Cards)
            foreach (var other in RunnerLocationCatalog.For(otherCard, StoragePaths, _config.GameFolder))
            {
                if (other.Key.Equals(target.Key, StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(other.Folder)) continue;
                if (LocationsOverlap(source, null, other.Folder, other.SingleFile) ||
                    LocationsOverlap(destination, null, other.Folder, other.SingleFile))
                    throw new IOException("The folder overlaps " + otherCard.Title + " (" + other.Label + ").");
            }
            if (LocBox.Show("Move the entire folder, including its mods and settings?\n\nFrom " + source + "\nTo " + destination,
                    card.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;

            using var mutation = _sharedSaves.BeginPrivateMutation();
            mutation.VerifyTarget(source);
            mutation.VerifyTarget(destination);
            var (win, progress) = CreateMoveProgressDialog("Move runner folder", "Moving runner: {0}% ({1} of {2})");
            var finished = false;
            win.Closing += (_, e) => { if (!finished) e.Cancel = true; };
            string? leftover = null;
            _runnerLocationMoving = true;
            async Task Transfer()
            {
                await Task.Yield();
                try
                {
                    await Task.Run(() => FolderTransfer.CopyThenRemove(source, destination, progress, FolderTransfer.Measure(source),
                        allowEmpty: true,
                        verifyCopy: staged => { if (target.Key == RunnerIds.Bogdy) BogdyPackage.PreparePortableAmd(staged); },
                        commit: () => Dispatcher.Invoke(() => SaveRunnerLocation(card, target, destination, protect: true, refresh: false))));
                }
                catch (FolderTransfer.LeftoverException ex) { leftover = ex.Message; }
                finally { finished = true; win.Close(); }
            }
            try
            {
                var work = Transfer();
                win.ShowDialog();
                await work;
            }
            finally { _runnerLocationMoving = false; }
            RelocateLaunchOptions(card.RunnerId, source, destination, null);
            RefreshRunnerLocations();
            LocBox.Show("Runner moved to " + destination + (leftover == null ? "" : "\n\n" + leftover),
                card.Title, MessageBoxButton.OK, leftover == null ? MessageBoxImage.Information : MessageBoxImage.Warning);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LocBox.Show("Could not move the runner folder.\n\n" + ex.Message, card.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }
}
