// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private enum FolderKind { Runners, Source, SharedCache, Cache, Pipelines }

    // The same resolved paths feed the picker, disk usage and cleanup checks. No saved
    // override means that the path will follow its parent the next time that parent moves.
    private sealed record Location(string Group, FolderKind Kind, string Label, string Default, string? Custom,
        Action<string>? Save, string? Note = null, bool AllowMove = true)
    {
        public bool IsCustom => !string.IsNullOrWhiteSpace(Custom);
        public string Folder => IsCustom ? Custom! : Default;
        public bool IsCache => Kind is FolderKind.SharedCache or FolderKind.Cache or FolderKind.Pipelines;
    }

    private IEnumerable<RunnerProfile> SourceProfiles => _profiles.Where(p => !p.IsPageRunner
        && !string.IsNullOrWhiteSpace(p.Id) && p.Id is not ("." or "..") && p.Id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    private static void SetChoice(Dictionary<string, string> values, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) values.Remove(key);
        else values[key] = value;
    }

    private void SaveLocation(string? old, string value, Action<string> assign)
    {
        assign(value);
        try { _configService.SaveOrThrow(_config); }
        catch { assign(old ?? ""); throw; }
    }

    private void SaveSourceFolder(RunnerProfile? profile, string value)
    {
        var map = _config.RunnerSourceFolders;
        var previous = profile == null ? _config.CustomRunnersDir : map.GetValueOrDefault(profile.Id);
        SaveLocation(previous, value, v =>
        {
            if (profile == null) _config.CustomRunnersDir = v;
            else SetChoice(map, profile.Id, v);
        });
        RunnerService.CustomRunnersRoot = _config.CustomRunnersDir;
        RunnerService.SourceFolders = new Dictionary<string, string>(map);
    }

    private List<Location> Locations()
    {
        var choices = new List<Location>
        {
            new("", FolderKind.Runners, "Runners Folder", Paths.Root, RunnerService.CustomRunnersRoot,
                v => SaveSourceFolder(null, v), "Source and builds"),
            new("", FolderKind.SharedCache, "Pipeline / Shader Cache", Path.Combine(Paths.DataHome, "victory", "cache"),
                RunnerService.CustomCacheRoot, v =>
                {
                    SaveLocation(_config.CustomCacheDir, v, x => _config.CustomCacheDir = x);
                    RunnerService.CustomCacheRoot = v;
                }, "VIctory")
        };

        void AddCache(string id, string fallback, bool shared = false, string? note = null)
        {
            var custom = _config.RunnerCacheFolders.GetValueOrDefault(id);
            choices.Add(new(id, FolderKind.Cache, "Cache", fallback, custom,
                v => SaveLocation(custom, v, x => SetChoice(_config.RunnerCacheFolders, id, x)),
                note ?? (shared && custom == null ? "Shared cache" : "Includes pipelines"), !shared || custom != null));
        }

        foreach (var p in SourceProfiles)
        {
            if (p.IsCustom && string.IsNullOrWhiteSpace(p.GitUrl) && !RunnerService.SourceFolders.ContainsKey(p.Id)
                && !_config.RunnerCacheFolders.ContainsKey(p.Id) && !Directory.Exists(RunnerService.SourceDir(p))) continue;
            choices.Add(new(p.Id, FolderKind.Source, p.Name, RunnerService.DefaultSourceDir(p),
                RunnerService.SourceFolders.GetValueOrDefault(p.Id), v => SaveSourceFolder(p, v), "Source and builds"));
            var vodka = p.Id == "vodka";
            var fallback = vodka ? Path.Combine(RunnerService.VodkaRootDirectory, "cache") : RunnerService.PipelineCacheDir;
            var key = RunnerCache.SourceKey(p.Id);
            if (_launchStore.Get(p.Id)?.Env.TryGetValue(key, out var explicitPath) == true)
                choices.Add(new(p.Id, FolderKind.Cache, "Cache", explicitPath ?? "", null, null, "Launch Options"));
            else
                AddCache(p.Id, fallback, shared: !vodka);
        }

        AddCache(RunnerCache.MiniXs, Path.Combine(MiniXsService.Dir, "cache"));
        AddCache(RunnerCache.ReVIctory, Path.Combine(ReVIctoryLocalFolder, "cache"));
        var darner = DarnerFolders.Read(_config.NvidiaFolder);
        var version = _config.NvidiaTag.TrimStart('v').Split('-')[0];
        var known = Version.TryParse(version, out var installed);
        var home = darner.ChosenHome ?? DarnerFolders.DefaultHome;
        var next = known ? installed! >= new Version(2026, 12, 10, 1)
            : Directory.Exists(Path.Combine(home, "cache-next")) || !Directory.Exists(Path.Combine(home, "cache"));
        var darnerDefault = darner.Cache ?? Path.Combine(home, next ? "cache-next" : "cache");
        if (darner.MovePending || darner.ChosenHome == null)
            choices.Add(new(RunnerCache.Darner, FolderKind.Cache, "Cache", darnerDefault, null, null, "Darner F1"));
        else
        {
            var separate = !known || installed! >= new Version(2026, 12, 8, 1);
            AddCache(RunnerCache.Darner, darnerDefault, note: separate ? "Darner" : "Includes pipelines");
            if (separate)
            {
                string pipeline;
                try { pipeline = PipelineDefault(choices[^1].Folder, darner.Data); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { pipeline = ""; }
                choices.Add(new(RunnerCache.Darner, FolderKind.Pipelines, "Pipeline Cache", pipeline,
                    _config.DarnerPipelineFolder, v => SaveLocation(_config.DarnerPipelineFolder, v, x => _config.DarnerPipelineFolder = x)));
            }
        }
        foreach (var runner in Enum.GetValues<CnfRunner>())
            AddCnfCacheLocations(choices, runner);
        return choices;
    }

    private static string PipelineDefault(string cache, string? data)
    {
        if (data != null)
        {
            var file = Path.Combine(data, "7952987A", "settings.ini");
            if (!File.Exists(file)) return Path.Combine(cache, "pipelines");
            var path = ReadCnfRows(file).LastOrDefault(r => r.Section == "layer" && r.Key == "pipeline_cache_dir")?.Value.Trim('"');
            if (!string.IsNullOrWhiteSpace(path) && !path.Equals("default", StringComparison.OrdinalIgnoreCase))
                return path;
        }
        return Path.Combine(cache, "pipelines");
    }

    private static void AddCnfCacheLocations(List<Location> choices, CnfRunner runner)
    {
        var group = runner.ToString();
        var root = CnfFolderOf(runner);
        var fallback = Path.Combine(root, "cache");
        try
        {
            var file = runner is CnfRunner.Community or CnfRunner.Amd ? CnfCacheFile.Open(root) : null;
            if (file == null)
            {
                choices.Add(new(group, FolderKind.Cache, "Cache", fallback, null, null, "Follows runner folder"));
                return;
            }
            var custom = file.Get(CnfCacheFile.Cache);
            var pipelines = file.Get(CnfCacheFile.Pipelines);
            var pipelineDefault = PipelineDefault(string.IsNullOrWhiteSpace(custom) ? fallback : custom, Path.Combine(root, "data"));
            choices.Add(new(group, FolderKind.Cache, "Cache", fallback, custom, v => file.Save(CnfCacheFile.Cache, v), "user.env"));
            choices.Add(new(group, FolderKind.Pipelines, "Pipeline Cache", pipelineDefault, pipelines,
                v => file.Save(CnfCacheFile.Pipelines, v), "user.env"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            choices.Add(new(group, FolderKind.Cache, "Cache", "", null, null, ex.Message));
        }
    }

    private bool _changingLocation;

    private bool CanChangeLocation()
    {
        if (IsEnabled && !LauncherBusy && !Progress.IsIndeterminate) return true;
        LocBox.Show("Wait for the current operation or game to finish before changing the folder.", "Folders",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private static bool SameFolder(string? a, string? b) =>
        string.Equals(a?.TrimEnd('\\', '/'), b?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private void ValidateLocation(Location choice, string path, bool movingFrom = false)
    {
        var folder = FolderMigration.Full(path);
        var root = choice.Kind == FolderKind.Runners;
        // Only the sources subfolder is managed. The parent can hold unrelated files, including config.json.
        if (root) folder = FolderMigration.Full(Path.Combine(folder, "sources"));
        var source = choice.Kind is FolderKind.Source or FolderKind.Runners;
        var managed = source && AtOrUnder(folder, Path.Combine(Paths.Root, "sources"));
        var normalCache = choice.IsCache && !choice.IsCustom && movingFrom && SameFolder(folder, choice.Default);
        if (ProtectedStoragePath(folder) && !(normalCache && choice.Group == RunnerCache.MiniXs
            && SameFolder(folder, Path.Combine(MiniXsService.Dir, "cache"))))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
        if ((!managed && AtOrUnder(folder, Paths.Root)) ||
            (AtOrUnder(folder, AppContext.BaseDirectory) && !(Paths.IsPortable && AtOrUnder(folder, Paths.DataHome))))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");

        var owners = new[] { CnfOriginalFolder, CnfCommunityFolder, CnfAmdFolder, CnfGimzzyFolder,
            RunnerService.VodkaRootDirectory, FoxHoundRoot, ReVIctoryLocalFolder, DarnerFolders.DefaultHome,
            MiniXsService.Dir, Path.Combine(Paths.DataHome, "victory") };
        foreach (var owner in owners)
        {
            if (!FolderMigration.Overlap(folder, owner)) continue;
            if (normalCache && (AtOrUnder(folder, Path.Combine(owner, "cache"))
                || AtOrUnder(folder, Path.Combine(owner, "cache-next")))) continue;
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
        }
        foreach (var other in Locations())
        {
            if (other.Kind == FolderKind.Runners || (choice.Kind == other.Kind && choice.Group == other.Group)) continue;
            if (root && other.Kind == FolderKind.Source && !other.IsCustom) continue;
            if (choice.Kind == FolderKind.SharedCache && other.Kind == FolderKind.Cache && !other.IsCustom
                && SameFolder(other.Folder, RunnerService.PipelineCacheDir)) continue;
            if (movingFrom && other.Group == choice.Group && !other.IsCustom && !choice.IsCustom &&
                (other.Kind == FolderKind.Pipelines || choice.Kind == FolderKind.Pipelines)) continue;
            if (movingFrom && other.Group == choice.Group && !other.IsCustom && other.Kind == FolderKind.Pipelines
                && SameFolder(other.Folder, Path.Combine(folder, "pipelines"))) continue;
            if (FolderMigration.Overlap(other.Folder, folder))
                throw new IOException("Another runner or cache already uses this folder: " + other.Folder);
        }
        if (!movingFrom && choice.Kind == FolderKind.Source && Directory.Exists(folder)
            && Directory.EnumerateFileSystemEntries(folder).Any() && !Directory.Exists(Path.Combine(folder, ".git")))
            throw new IOException("Choose an empty folder or the runner's source folder.");
    }

    private List<FolderMigration.Part> LocationParts(Location choice, string target)
    {
        ValidateLocation(choice, choice.Folder, movingFrom: true);
        if (choice.Kind != FolderKind.Runners) return [new(choice.Folder, target)];
        var parts = new List<FolderMigration.Part>();
        foreach (var p in SourceProfiles.Where(p => !RunnerService.SourceFolders.ContainsKey(p.Id)))
        {
            var dir = RunnerService.SourceDir(p);
            if (Directory.Exists(dir)) parts.Add(new(dir, Path.Combine(target, "sources", p.Id)));
        }
        return parts;
    }

    private void ChangeLocation(Location choice, bool move, bool reset)
    {
        if (choice.Save == null || !CanChangeLocation()) return;
        try
        {
            var picked = reset ? choice.Default : PickFolder("Choose the new folder", choice.Folder);
            if (picked == null || (!reset && SameFolder(choice.Folder, picked))) return;
            var current = Locations().SingleOrDefault(x => x.Group == choice.Group && x.Kind == choice.Kind);
            if (current?.Save == null || !SameFolder(current.Folder, choice.Folder) || !SameFolder(current.Default, choice.Default))
                throw new IOException("The folder changed. Refresh Folders and try again.");
            var target = reset ? picked : FolderMigration.Full(picked);
            if (!reset && !SameFolder(target, choice.Default)) ValidateLocation(choice, target);
            var value = reset || SameFolder(target, choice.Default) ? "" : target;
            var parts = move ? LocationParts(choice, target) : [];
            var text = Localizer.T(choice.Label);
            if (choice.Note == "user.env") text += " · user.env";
            if (!ApplyLocation(text, choice.Folder, target, parts, () => choice.Save(value))) return;
            if (choice.Kind is FolderKind.Runners or FolderKind.Source)
            {
                foreach (var p in SourceProfiles) SyncCardInstallState(p, _runners.IsInstalled(p));
                UpdateOneClickState();
                LoadLaunchOptionsEditor();
                _ = RefreshVersionAsync();
                _ = CheckAllRunnersHealthAsync();
            }
        }
        catch (Exception ex) { LocationError(ex.Message); }
    }

    private static void LocationError(string message) =>
        LocBox.Show(message, "Folders", MessageBoxButton.OK, MessageBoxImage.Warning);

    private bool ApplyLocation(string label, string from, string to, List<FolderMigration.Part> parts, Action save)
    {
        if (!CanChangeLocation()) return false;
        var prompt = parts.Count > 0
            ? Localizer.T("Move these files and use the new folder?")
            : Localizer.T("Use this folder? No files will be moved or deleted.");
        var paths = parts.Count > 0
            ? string.Join("\n\n", parts.Select(p => p.From + "\n→ " + p.To))
            : from + "\n→ " + to;
        if (LocBox.Show($"{label}\n\n{prompt}\n\n{paths}", "Folders", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes || !CanChangeLocation()) return false;

        if (parts.Count == 0)
        {
            try { save(); }
            catch (Exception ex) { LocationError(ex.Message); return false; }
        }
        else
        {
            var dialog = NewDialog(Localizer.T("Move folder"), 490, 160);
            var status = Txt(Localizer.T("Preparing the move..."), 13, "Text.Heading");
            var bar = new ProgressBar { Height = 16, IsIndeterminate = true, Margin = new Thickness(0, 10, 0, 0) };
            dialog.Content = DialogLayout(new UIElement[] { status, bar });
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                bar.IsIndeterminate = false;
                bar.Value = p.Total > 0 ? 100.0 * p.Done / p.Total : 100;
                status.Text = $"{RunnerService.FormatBytes(p.Done)} / {RunnerService.FormatBytes(p.Total)}";
            });
            string? error = null, warning = null;
            _changingLocation = true;
            dialog.Closing += (_, e) => e.Cancel = _changingLocation;
            dialog.ContentRendered += async (_, _) =>
            {
                try { warning = await FolderMigration.RunAsync(parts, save, progress); }
                catch (Exception ex) { error = ex.Message; }
                finally { _changingLocation = false; dialog.Close(); }
            };
            try { dialog.ShowDialog(); }
            finally { _changingLocation = false; }
            if (error != null) { LocationError(error); return false; }
            if (warning != null) LocationError(warning);
        }
        RefreshFoldersPage();
        return true;
    }
}
