// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _releaseWindowOpen;
    private static string ReleaseStorage => Path.Combine(Paths.Root, "runner-releases");
    private RunnerReleasePolicy ReleasePolicy(string id) => _config.GetReleasePolicy(id);
    private string ReleaseFolder(string id) => id switch
    { "foxhound" => FoxHoundRoot, "leila" => _config.LeilaFolder, _ => _config.NvidiaFolder };
    private string LegacyTag(string id) => id switch
    { "foxhound" => _config.FoxHoundTag, "leila" => _config.LeilaTag, _ => _config.NvidiaTag };

    private string ReleaseExecutable(RunnerDistribution distribution, string folder, string fallback)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "";
        try
        {
            // Recover an interrupted transaction before the launcher can offer Play.
            var state = new RunnerInstallation(distribution, folder, ReleaseStorage).Read();
            var name = state.Installed?.Executable ?? fallback;
            if (!distribution.ManagedFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) return "";
            if (state.Installed == null && distribution.Id == "nvidia" && !File.Exists(Path.Combine(folder, name))) name = "victory.exe";
            return Path.Combine(folder, name);
        }
        catch { return ""; } // management dialog reports the recovery error; never launch a mixed installation
    }

    private string SaveReleaseLocation(RunnerDistribution distribution, string folder, RunnerInstallationState state)
    {
        var tag = state.Installed?.Tag ?? "";
        switch (distribution.Id)
        {
            case "foxhound": _config.FoxHoundTag = tag; break;
            case "leila": _config.LeilaFolder = folder; _config.LeilaTag = tag; break;
            case "nvidia": _config.NvidiaFolder = folder; _config.NvidiaTag = tag; break;
        }
        try { _configService.Save(_config); return ""; }
        catch (Exception ex)
        {
            // Binary state is already committed and is authoritative. Do not misreport a successful activation as a failed download.
            return "\nBinaries were committed, but launcher settings could not be saved: " + ex.Message +
                "\nInstallation folder: " + folder;
        }
    }

    private static void EnsureRunnerStopped(RunnerDistribution distribution, string folder)
    {
        foreach (var name in distribution.ManagedFiles.Where(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
        {
            using (process)
            {
                string? path;
                try { path = process.MainModule?.FileName; }
                catch { throw new IOException($"Close {name} before changing runner versions (its process path could not be checked)."); }
                if (path == null || string.Equals(Path.GetFullPath(path), Path.Combine(Path.GetFullPath(folder), name), StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"Close {name} and the game before changing runner versions.");
            }
        }
    }

    private async Task ShowRunnerReleasesAsync(RunnerDistribution distribution)
    {
        if (_releaseWindowOpen || _launchCts != null || _nvidiaRunning) return;
        _releaseWindowOpen = true;
        _foxBusy = distribution.Id == "foxhound";
        _leilaBusy = distribution.Id == "leila";
        _nvidiaBusy = distribution.Id == "nvidia";
        try { await OpenRunnerReleasesAsync(distribution); }
        catch (Exception ex) { LocBox.Show("Could not manage runner versions: " + ex.Message, distribution.Name, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            _releaseWindowOpen = false;
            _foxBusy = _leilaBusy = _nvidiaBusy = false;
            UpdateFoxHoundState(); UpdateNvidiaState(); UpdateLeilaButtons();
            await RefreshVersionAsync();
        }
    }

    private Task OpenRunnerReleasesAsync(RunnerDistribution distribution)
    {
        var folder = ReleaseFolder(distribution.Id);
        if (string.IsNullOrWhiteSpace(folder))
        {
            var picker = new Microsoft.Win32.OpenFolderDialog
            {
                Title = distribution.Id == "nvidia" ? "Choose the folder with your game files and exe" : "Choose the runner installation folder"
            };
            if (picker.ShowDialog(this) != true) return Task.CompletedTask;
            folder = picker.FolderName;
        }
        var installation = new RunnerInstallation(distribution, folder, ReleaseStorage);
        EnsureRunnerStopped(distribution, folder);
        var state = installation.Read();
        var policy = ReleasePolicy(distribution.Id);
        var catalog = new RunnerReleaseCatalog(RunnerReleaseHttp);
        var releases = new List<ReleaseArtifact>();
        var window = NewDialog(distribution.Name + " — Versions", 700, 650);
        var channel = new ComboBox { ItemsSource = Enum.GetValues<ReleaseChannel>(), SelectedItem = policy.Channel, Margin = new Thickness(0, 6, 0, 10) };
        var versions = new ComboBox { Margin = new Thickness(0, 6, 0, 10) };
        var installed = Txt("", 14, "#F8FAFC");
        var latest = Txt("Loading releases…", 14, "#F8FAFC");
        var status = Txt("", 13, "#F8FAFC");
        var pinState = Txt("", 14, "#F8FAFC");
        Button Button(string label) => new() { Content = label, Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 4, 8, 4), Padding = new Thickness(12, 8, 12, 8) };
        var install = Button("Install selected version");
        var pin = Button("Pin selected version");
        var unpin = Button("Unpin / resume updates");
        var rollback = Button("Rollback");
        var refresh = Button("Refresh releases");
        var changelog = Button("Upstream changelog");
        var close = Button("Close"); close.IsCancel = true;
        var busy = false;
        var restoringChannel = false;
        string InstalledText() => state.Installed?.Tag is { Length: > 0 } tag
            ? tag + (state.Installed.Artifact?.Prerelease == true ? " (Experimental)" : "")
            : LegacyTag(distribution.Id) is { Length: > 0 } legacy ? legacy + " (legacy; artifact unknown)" : "Unknown / not installed";
        void Update()
        {
            installed.Text = "Installed: " + InstalledText();
            pinState.Text = policy.PinnedTag == null ? "Normal updates (not pinned)" : "Pinned: " + policy.PinnedTag;
            install.IsEnabled = !busy && versions.SelectedItem is ReleaseArtifact selected && (policy.PinnedTag == null || policy.PinnedTag == selected.Tag);
            pin.IsEnabled = !busy && versions.SelectedItem is ReleaseArtifact;
            unpin.IsEnabled = !busy && policy.PinnedTag != null;
            rollback.IsEnabled = !busy && state.Previous != null;
            channel.IsEnabled = versions.IsEnabled = refresh.IsEnabled = close.IsEnabled = !busy;
        }
        void Filter()
        {
            var old = (versions.SelectedItem as ReleaseArtifact)?.Tag;
            var available = ReleaseSelection.ForChannel(releases, policy.Channel).ToList();
            versions.ItemsSource = available;
            versions.SelectedItem = available.FirstOrDefault(r => r.Tag == (policy.PinnedTag ?? old)) ?? available.FirstOrDefault();
            Update();
        }
        async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true; Update();
            try { await action(); }
            catch (Exception ex) { status.Text = "Operation failed: " + ex.Message; }
            finally { busy = false; Update(); }
        }
        async Task Refresh()
        {
            // Clear stale choices on error; rollback remains available offline.
            releases.Clear(); Filter();
            latest.Text = "Loading releases…";
            releases = await catalog.GetAsync(distribution);
            latest.Text = distribution == RunnerDistribution.Darner ? "Latest listed version: " + releases.First().Tag :
                "Latest Stable: " + (releases.FirstOrDefault(r => !r.Prerelease)?.Tag ?? "unavailable") +
                "\nLatest Experimental: " + (releases.FirstOrDefault(r => r.Prerelease)?.Tag ?? "unavailable");
            Filter();
            if (releases.Count == 0) status.Text = "No published releases with supported artifacts were found.";
        }
        channel.SelectionChanged += (_, _) =>
        {
            if (restoringChannel || channel.SelectedItem is not ReleaseChannel value) return;
            var previous = policy.Channel;
            try { policy.Channel = value; _configService.Save(_config); Filter(); }
            catch (Exception ex)
            {
                policy.Channel = previous;
                restoringChannel = true; channel.SelectedItem = previous; restoringChannel = false;
                status.Text = "Could not save channel: " + ex.Message;
            }
        };
        versions.SelectionChanged += (_, _) =>
        {
            if (versions.SelectedItem is ReleaseArtifact selected)
                status.Text = ReleaseSelection.Compare(state.Installed?.Artifact, selected, policy) switch
                {
                    ArtifactStatus.ChangedArtifact => "The artifact changed under the same tag. Click Install to explicitly update it.",
                    ArtifactStatus.Unchanged => "This artifact is already installed. Install explicitly reinstalls it.",
                    ArtifactStatus.Pinned => "Unpin before installing a different version.",
                    ArtifactStatus.Unknown => "Installed artifact identity is unknown. An explicit install records it.",
                    _ => "Selected release: " + selected.Label
                };
            Update();
        };
        pin.Click += async (_, _) => await Run(() =>
        {
            var previous = policy.PinnedTag;
            try { policy.PinnedTag = ((ReleaseArtifact)versions.SelectedItem).Tag; _configService.Save(_config); }
            catch { policy.PinnedTag = previous; throw; }
            status.Text = "Pinned. Other versions cannot replace it until you unpin."; return Task.CompletedTask;
        });
        unpin.Click += async (_, _) => await Run(() =>
        {
            var previous = policy.PinnedTag;
            try { policy.PinnedTag = null; _configService.Save(_config); }
            catch { policy.PinnedTag = previous; throw; }
            status.Text = "Normal updates resumed. No files were changed."; return Task.CompletedTask;
        });
        refresh.Click += async (_, _) => await Run(Refresh);
        changelog.Click += (_, _) =>
        {
            var url = (versions.SelectedItem as ReleaseArtifact)?.ReleaseUrl;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") url = distribution.ReleasesUrl;
            try { Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        install.Click += async (_, _) => await Run(async () =>
        {
            var selected = (ReleaseArtifact)versions.SelectedItem;
            if (policy.PinnedTag != null && policy.PinnedTag != selected.Tag) throw new InvalidOperationException("Unpin before changing versions.");
            // Re-read metadata immediately before download, so a mutable asset isn't installed under stale identity.
            var fresh = (await catalog.GetAsync(distribution)).FirstOrDefault(r => r.Tag == selected.Tag)
                ?? throw new InvalidOperationException("Selected release is no longer available.");
            if (fresh.Prerelease && policy.Channel != ReleaseChannel.Experimental) throw new InvalidOperationException("This release is now experimental. Select Experimental explicitly.");
            if (fresh.Prerelease && !policy.ExperimentalAcknowledged)
            {
                if (LocBox.Show("This is an experimental pre-release. It may have graphics regressions or crash. Newer settings and profiles may be incompatible with older binaries. Continue?",
                    distribution.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                policy.ExperimentalAcknowledged = true;
                try { _configService.Save(_config); } catch { policy.ExperimentalAcknowledged = false; throw; }
            }
            if (ReleaseSelection.Compare(state.Installed?.Artifact, fresh, policy) == ArtifactStatus.ChangedArtifact ||
                ReleaseSelection.Compare(selected, fresh, policy) == ArtifactStatus.ChangedArtifact)
                if (LocBox.Show("Upstream replaced this release's artifact without changing its tag. Install the updated artifact?", distribution.Name,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            EnsureRunnerStopped(distribution, folder);
            var installedTag = state.Installed?.Tag ?? LegacyTag(distribution.Id);
            if (installedTag.Length > 0 && installedTag != fresh.Tag &&
                LocBox.Show("Install " + fresh.Label + "? User data will stay unchanged. Older binaries may not understand configuration or profiles migrated by newer versions.",
                    distribution.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            var staging = installation.NewStagingDirectory();
            status.Text = "Downloading and verifying…";
            try
            {
                var hash = await Task.Run(() => new RunnerArtifactValidator(RunnerReleaseHttp).PrepareAsync(distribution, fresh, staging));
                EnsureRunnerStopped(distribution, folder);
                status.Text = "Activating verified binaries…";
                var legacyTag = LegacyTag(distribution.Id);
                await Task.Run(() => installation.Activate(Path.Combine(staging, "payload"), fresh, hash, legacyTag));
                state = installation.Read();
                var settingsNote = SaveReleaseLocation(distribution, folder, state);
                status.Text = fresh.Digest == null ? "Installed. No authoritative digest was supplied; SHA-256 recorded locally. Rollback keeps user data unchanged."
                    : "Installed. Upstream SHA-256 verified. Rollback keeps user data unchanged.";
                status.Text += settingsNote;
            }
            finally { installation.CleanStaging(staging); }
        });
        rollback.Click += async (_, _) => await Run(async () =>
        {
            if (LocBox.Show("Restore the previous runner binaries? Saves, profiles, configuration and shader caches will stay as they are. Older binaries may not understand data migrated by a newer runner. The restored version will be pinned.",
                distribution.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            EnsureRunnerStopped(distribution, folder);
            // Persist the pin first; if that fails no binaries change. A failed rollback remains safely pinned.
            var oldPin = policy.PinnedTag;
            policy.PinnedTag = state.Previous!.Tag.Length > 0 ? state.Previous.Tag : "legacy-unknown";
            try { _configService.Save(_config); } catch { policy.PinnedTag = oldPin; throw; }
            status.Text = "Restoring previous binaries…";
            await Task.Run(installation.Rollback); state = installation.Read();
            var settingsNote = SaveReleaseLocation(distribution, folder, state);
            status.Text = "Previous binaries restored and pinned. User data was not reverted." + settingsNote;
        });
        window.Closing += (_, e) => { if (busy) e.Cancel = true; };
        var actions = new WrapPanel();
        foreach (var button in new[] { install, pin, unpin, rollback, refresh, changelog }) actions.Children.Add(button);
        var body = new StackPanel();
        var channelLabel = Txt("Channel", 13, "#F8FAFC");
        if (distribution == RunnerDistribution.Darner) channel.Visibility = channelLabel.Visibility = Visibility.Collapsed;
        foreach (var element in new UIElement[]
        {
            Txt(distribution.Name + "\n" + folder, 14, "#F8FAFC"), installed, latest,
            channelLabel, channel, pinState, Txt("Version", 13, "#F8FAFC"), versions, actions, status
        }) body.Children.Add(element);
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.MaxWidth = SystemParameters.WorkArea.Width;
        window.Content = DialogLayout(new UIElement[] { new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(200, window.MaxHeight - 160) } }, close);
        window.Loaded += async (_, _) => await Run(Refresh);
        Update(); window.ShowDialog();
        return Task.CompletedTask;
    }
}
