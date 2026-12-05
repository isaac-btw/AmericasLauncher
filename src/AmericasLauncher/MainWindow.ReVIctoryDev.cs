// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// ReVIctory page > gear > Developer mode: instead of downloading a release's victory.exe, clone the repository (or a
/// fork, any branch) and build victory.exe from it, so the code can be changed and rebuilt by hand. The clone lives in
/// &lt;runners folder&gt;\sources\revictory-dev and is a normal full git clone: "Get / update source" never discards
/// local work (it only fast-forwards a clean tree), and Build always runs cargo, so uncommitted edits are built too.
/// A successful build becomes the victory.exe that Launch ReVIctory starts.
/// </summary>
public partial class MainWindow
{
    private const string ReviDevId = "revictory-dev";

    private RunnerProfile ReviDevProfile => new()
    {
        Id = ReviDevId,
        Name = "ReVIctory (developer build)",
        GitUrl = ReviDevRepo,
        Exe = @"target\release\victory.exe",
        Dependencies =
        {
            new Dependency { Name = "Git", WingetId = "Git.Git", Check = "command:git" },
            new Dependency
            {
                Name = "Visual Studio Build Tools (C++)", WingetId = "Microsoft.VisualStudio.2022.BuildTools", Check = "vsbuildtools",
                WingetOverride = "--wait --passive --norestart --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
            },
            new Dependency { Name = "Rust (rustup)", WingetId = "Rustlang.Rustup", Check = "command:rustup" },
        },
        // The repository pins its toolchain (rust-toolchain.toml); rustup installs it on first use.
        BuildCommands = { "cargo build --release -p victory" },
    };

    private string ReviDevRepo => string.IsNullOrWhiteSpace(_config.ReVIctoryDevRepo)
        ? "https://github.com/ReTerryDavis/ReVIctory.git" : _config.ReVIctoryDevRepo.Trim();

    private string ReviDevDir => RunnerService.SourceDir(ReviDevProfile);

    private bool ReviDevHasSource => Directory.Exists(Path.Combine(ReviDevDir, ".git"));

    private void UpdateReVIctoryDevState()
    {
        if (ReVIctoryDevCard == null) return;
        var on = _config.ReVIctoryDevMode;
        ReVIctoryDevCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ReVIctoryDevModeButton.Content = on ? "Developer mode: ON" : "Developer mode: OFF";
        if (!on) return;
        if (ReviDevRepoBox.Text.Length == 0) ReviDevRepoBox.Text = ReviDevRepo;
        if (ReviDevBranchBox.Text.Length == 0) ReviDevBranchBox.Text = _config.ReVIctoryDevBranch;
        ReviDevFolderText.Text = "Source folder: " + ReviDevDir + (ReviDevHasSource ? "" : " (not cloned yet)");
        var idle = !_reviBusy && !_reviRunning;
        ReviDevSourceButton.IsEnabled = idle;
        ReviDevBuildButton.IsEnabled = idle && ReviDevHasSource;
        ReviDevOpenButton.IsEnabled = ReviDevHasSource;
        ReviDevRepoBox.IsEnabled = ReviDevBranchBox.IsEnabled = idle;
    }

    private void ReVIctoryDevMode_Click(object sender, RoutedEventArgs e)
    {
        ReVIctoryGearMenu.IsOpen = false;
        _config.ReVIctoryDevMode = !_config.ReVIctoryDevMode;
        _configService.Save(_config);
        UpdateReVIctoryDevState();
    }

    private void ReviDevSaveBoxes()
    {
        _config.ReVIctoryDevRepo = ReviDevRepoBox.Text.Trim();
        _config.ReVIctoryDevBranch = ReviDevBranchBox.Text.Trim();
        _configService.Save(_config);
    }

    private async Task<string> ReviDevGitAsync(string args) =>
        (await ProcessRunner.RunAndCaptureAsync("git", args, ReviDevDir)).Trim();

    /// <summary>Get / update source: clone, or fetch and fast-forward. Local changes and local commits are never discarded.</summary>
    private async void ReviDevSource_Click(object sender, RoutedEventArgs e)
    {
        if (_reviBusy || _reviRunning) return;
        ReviDevSaveBoxes();
        _reviBusy = true;
        _reviNote = "Getting the source...";
        UpdateReVIctoryState();
        var dir = ReviDevDir;
        var branch = _config.ReVIctoryDevBranch;
        try
        {
            var p = ReviDevProfile;
            ReVIctoryLog("=== ReVIctory (developer): checking git ===");
            if (!await new DependencyService().EnsureAsync(p.Dependencies[0], ReVIctoryLog)) { _reviNote = "Git is needed."; return; }

            if (!ReviDevHasSource)
            {
                if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    _reviNote = $"{dir} exists but is not a git clone. Move it away, then try again.";
                    ReVIctoryLog("[!!] " + _reviNote);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
                var b = branch.Length > 0 ? $"--branch \"{branch}\" " : "";
                ReVIctoryLog($"=== Cloning {ReviDevRepo} {branch} (full history, so you can switch branches and commit) ===");
                if (await ProcessRunner.RunAsync("git", $"clone {b}\"{ReviDevRepo}\" \"{dir}\"", null, ReVIctoryLog) != 0)
                {
                    _reviNote = "git clone failed (see the log). Check the repository URL and branch.";
                    return;
                }
                _reviNote = "Source cloned. Change what you like in the folder, then click Build.";
                return;
            }

            // Point origin at the URL in the box (switching to a fork keeps the clone).
            var origin = await ReviDevGitAsync("remote get-url origin");
            if (!string.Equals(origin, ReviDevRepo, StringComparison.OrdinalIgnoreCase))
            {
                ReVIctoryLog($"origin: {origin} -> {ReviDevRepo}");
                await ProcessRunner.RunAsync("git", $"remote set-url origin \"{ReviDevRepo}\"", dir, ReVIctoryLog);
            }
            ReVIctoryLog("=== git fetch ===");
            if (await ProcessRunner.RunAsync("git", "fetch --prune origin", dir, ReVIctoryLog) != 0)
            {
                _reviNote = "git fetch failed (see the log).";
                return;
            }
            var dirty = (await ReviDevGitAsync("status --porcelain")).Length > 0;
            var current = await ReviDevGitAsync("rev-parse --abbrev-ref HEAD");
            if (branch.Length > 0 && !string.Equals(current, branch, StringComparison.Ordinal))
            {
                if (dirty)
                {
                    _reviNote = $"You have uncommitted changes on '{current}': commit or stash them before switching to '{branch}'.";
                    ReVIctoryLog("[!!] " + _reviNote);
                    return;
                }
                ReVIctoryLog($"=== Switching to {branch} ===");
                if (await ProcessRunner.RunAsync("git", $"checkout \"{branch}\"", dir, ReVIctoryLog) != 0)
                {
                    _reviNote = $"Could not check out '{branch}' (see the log).";
                    return;
                }
                current = branch;
            }
            if (dirty)
            {
                ReVIctoryLog("You have local changes (kept as they are):");
                foreach (var l in (await ReviDevGitAsync("status --short")).Split('\n').Take(30)) ReVIctoryLog("    " + l.TrimEnd());
                _reviNote = "Fetched. Not merged because of your local changes; commit or stash them to update.";
                return;
            }
            var before = await ReviDevGitAsync("rev-parse --short HEAD");
            if (await ProcessRunner.RunAsync("git", "merge --ff-only @{u}", dir, ReVIctoryLog) != 0)
            {
                _reviNote = "Could not fast-forward (your branch has its own commits, or no upstream). Merge or rebase it yourself.";
                ReVIctoryLog("[!!] " + _reviNote);
                return;
            }
            var after = await ReviDevGitAsync("rev-parse --short HEAD");
            if (before == after) _reviNote = $"Source is up to date ({current} {after}).";
            else
            {
                ReVIctoryLog($"[ok] {before} -> {after}:");
                foreach (var l in (await ReviDevGitAsync($"log --oneline --no-decorate -n 30 {before}..{after}")).Split('\n')) ReVIctoryLog("    " + l.TrimEnd());
                _reviNote = $"Source updated {before} -> {after}. Click Build.";
            }
        }
        catch (Exception ex)
        {
            _reviNote = "ERROR: " + ex.Message;
            ReVIctoryLog(_reviNote);
        }
        finally
        {
            _reviBusy = false;
            UpdateReVIctoryState();
        }
    }

    /// <summary>Build: cargo build of the clone as it is (uncommitted edits included); the result becomes the victory.exe to launch.</summary>
    private async void ReviDevBuild_Click(object sender, RoutedEventArgs e)
    {
        if (_reviBusy || _reviRunning || !ReviDevHasSource) return;
        _reviBusy = true;
        _reviNote = "Building (the first build takes several minutes)...";
        UpdateReVIctoryState();
        try
        {
            var p = ReviDevProfile;
            // BuildAsync skips a build when the commit was built before; here local edits must always be built
            // (cargo itself only rebuilds what changed).
            _config.InstalledVersions.Remove(ReviDevId);
            var ok = await _runners.BuildAsync(p, _config, ReVIctoryLog);
            var exe = RunnerService.ExePath(p);
            if (!ok || !File.Exists(exe))
            {
                _reviNote = "Build failed (see the log).";
                return;
            }
            var head = await ReviDevGitAsync("rev-parse --short HEAD");
            var dirty = (await ReviDevGitAsync("status --porcelain")).Length > 0;
            _config.ReVIctoryFolder = Path.GetDirectoryName(exe)!;
            _config.ReVIctoryTag = $"dev {head}" + (dirty ? " + local changes" : "");
            _configService.Save(_config);
            ReviDevPointAtGame();
            _reviNote = null;
            ReVIctoryLog($"[ok] Built {exe} ({_config.ReVIctoryTag}). Launch ReVIctory now starts this build; Install brings back a release.");
        }
        catch (Exception ex)
        {
            _reviNote = "ERROR: " + ex.Message;
            ReVIctoryLog(_reviNote);
        }
        finally
        {
            _reviBusy = false;
            UpdateReVIctoryState();
        }
    }

    /// <summary>
    /// A built victory.exe is not next to the game, so its own window would ask for the game. When ReVIctory has not
    /// been told one yet, the game in the Game Folder is written into its settings (launcher.txt "exe=").
    /// </summary>
    private void ReviDevPointAtGame()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_config.GameFolder)) return;
            var game = Path.Combine(_config.GameFolder, "game_scarlett_master.exe");
            if (!File.Exists(game)) return;
            var own = ReviLines(ReviLauncherFile);
            if (own.TryGetValue("exe", out var exe) && File.Exists(exe)) return;
            ReviSetLines(ReviLauncherFile, new Dictionary<string, string> { ["exe"] = game });
            ReVIctoryLog($"ReVIctory will start the game at {game}.");
        }
        catch (Exception ex) { ReVIctoryLog("Could not set the game for ReVIctory: " + ex.Message); }
    }

    private void ReviDevOpen_Click(object sender, RoutedEventArgs e)
    {
        if (ReviDevHasSource) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ReviDevDir}\"") { UseShellExecute = true });
    }
}
