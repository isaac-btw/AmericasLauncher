// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// After any runner is installed for the very first time, if Backup History or Shared Saves contains backups,
/// offer to copy one into the new runner's data\7952987A\saves folder (creating the folder if it does not exist).
/// </summary>
public partial class MainWindow
{
    private List<(SaveBackupStore Store, SaveBackupStore.Entry Entry)> CollectAvailableBackupSaves()
    {
        var items = new List<(SaveBackupStore Store, SaveBackupStore.Entry Entry)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddFrom(SaveBackupStore store)
        {
            List<SaveBackupStore.Entry> list;
            try { list = store.List(); }
            catch { return; }

            foreach (var entry in list)
            {
                var key = !string.IsNullOrWhiteSpace(entry.Hash) ? entry.Hash : $"{store.Root}|{entry.File}";
                if (!seen.Add(key)) continue;
                if (!File.Exists(store.PathOf(entry))) continue;
                items.Add((store, entry));
            }
        }

        AddFrom(BackupStore);
        AddFrom(_sharedSaves.Backups);

        return items
            .OrderByDescending(x => x.Entry.SavedAtUtc ?? x.Entry.CreatedUtc)
            .Take(SaveBackupStore.SlotCount)
            .ToList();
    }

    private void OfferSaveCopyOnFirstInstall(string runnerName, string dataDir, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(dataDir)) return;

        // Issue #1322: if Shared saves is already turned on, offer to join the new runner directly.
        try
        {
            if (_sharedSaves.Read() is { Enabled: true } shared)
            {
                var savesDir = Path.Combine(dataDir, shared.Title, "saves");
                if (!shared.Runners.Any(r => string.Equals(r.Folder, savesDir, StringComparison.OrdinalIgnoreCase)))
                {
                    var join = LocBox.Show(
                        $"Shared saves is turned on. Would you like {runnerName} to use the shared save folder?",
                        runnerName,
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (join == MessageBoxResult.Yes)
                    {
                        ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, savesDir);
                        Directory.CreateDirectory(savesDir);
                        var runnerId = runnerName.ToLowerInvariant().Replace(' ', '-');
                        _sharedSaves.AddRunner(new SharedSaves.Runner(runnerId, runnerName, savesDir));
                        var joinedMsg = $"{runnerName} joined Shared saves.";
                        log?.Invoke(joinedMsg);
                        LocBox.Show(joinedMsg, runnerName, MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("[!!] Could not add runner to Shared saves: " + ex.Message);
        }

        var saves = CollectAvailableBackupSaves();
        if (saves.Count == 0) return;

        var answer = LocBox.Show(
            $"Would you like to copy your save from another runner into {runnerName}?",
            runnerName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var picked = PickFirstInstallSave(runnerName, saves);
        if (picked is not { } chosen) return;

        var targetSaves = Path.Combine(dataDir, "7952987A", "saves");
        try
        {
            using (var mutation = _sharedSaves.BeginPrivateMutation())
            {
                ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, targetSaves);
                mutation.VerifyTarget(targetSaves);
                if (Directory.Exists(targetSaves)) FolderTransfer.Measure(targetSaves);
                ExtractBackupZipToSaves(chosen.Store.PathOf(chosen.Entry), targetSaves);
            }
            var title = string.IsNullOrWhiteSpace(chosen.Entry.Title) ? "Save" : chosen.Entry.Title;
            var msg = $"Copied \"{title}\" ({chosen.Entry.Progress:0.0}%) into {targetSaves}.";
            log?.Invoke(msg);
            LocBox.Show(msg, runnerName, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            var err = $"Could not copy save into {runnerName}: {ex.Message}";
            log?.Invoke("[!!] " + err);
            LocBox.Show(err, runnerName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private (SaveBackupStore Store, SaveBackupStore.Entry Entry)? PickFirstInstallSave(
        string runnerName,
        List<(SaveBackupStore Store, SaveBackupStore.Entry Entry)> saves)
    {
        (SaveBackupStore Store, SaveBackupStore.Entry Entry)? result = null;
        var win = NewDialog($"Copy save into {runnerName}", 500, double.NaN);
        win.SizeToContent = SizeToContent.Height;

        var stack = new StackPanel();
        stack.Children.Add(Txt("Choose a save from Backup History or Shared Saves:", 14, "Text.Heading"));

        foreach (var item in saves)
        {
            var entry = item.Entry;
            var title = string.IsNullOrWhiteSpace(entry.Title) ? "Untitled save" : entry.Title;
            var pct = $"{entry.Progress:0.0}%";
            var sourceLabel = item.Store == _sharedSaves.Backups ? "Shared Saves" : entry.Source;
            var label = string.IsNullOrWhiteSpace(sourceLabel)
                ? $"{title}  —  {pct}"
                : $"{title}  —  {pct}  ({sourceLabel})";

            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource("SecondaryButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 9, 14, 9),
                Margin = new Thickness(0, 6, 0, 0),
                ToolTip = entry.SavedAtUtc is { } dt ? $"Saved {dt.ToLocalTime():g}" : null,
            };
            button.Click += (_, _) =>
            {
                result = item;
                win.Close();
            };
            stack.Children.Add(button);
        }

        var cancel = new Button
        {
            Content = "Cancel",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 8, 18, 8),
            IsCancel = true,
        };
        cancel.Click += (_, _) => win.Close();

        win.Content = DialogLayout(new ScrollViewer { Content = stack, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, cancel);
        win.ShowDialog();
        return result;
    }

    private static void ExtractBackupZipToSaves(string zipPath, string targetSavesDir)
    {
        Directory.CreateDirectory(targetSavesDir);
        var fullRoot = Path.GetFullPath(targetSavesDir);
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (rel.StartsWith("saves" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                rel = rel["saves".Length..].TrimStart(Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(rel)) continue;

            var dest = Path.GetFullPath(Path.Combine(fullRoot, rel));
            if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }
}
