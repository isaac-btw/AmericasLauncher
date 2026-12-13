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
        Action<string>? Save, string? Note = null, bool AllowMove = true, bool External = false)
    {
        public bool IsCustom => !string.IsNullOrWhiteSpace(Custom);
        public string Folder => IsCustom ? Custom! : Default;
        public bool Protected => External || (IsCustom && Kind is not (FolderKind.Runners or FolderKind.SharedCache));
        public bool IsCache => Kind is FolderKind.SharedCache or FolderKind.Cache or FolderKind.Pipelines;
    }

    private IEnumerable<RunnerProfile> SourceProfiles => _profiles.Where(p => !p.IsPageRunner
        && !string.IsNullOrWhiteSpace(p.Id) && !p.Id.EndsWith('.') && !p.Id.EndsWith(' ')
        && p.Id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    private static void SetChoice(Dictionary<string, string> values, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) values.Remove(key);
        else values[key] = value;
    }

    private void SaveLocation(string? old, string value, Action<string> assign)
    {
        assign(value);
        try { _configService.SaveOrThrow(_config); }
        catch (Exception ex)
        {
            assign(old ?? "");
            throw new IOException(Paths.ConfigFile + "\n" + ex.Message, ex);
        }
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

        void AddCache(string id, string fallback, bool shared = false, string? note = null, bool external = false)
        {
            var custom = _config.RunnerCacheFolders.GetValueOrDefault(id);
            choices.Add(new(id, FolderKind.Cache, "Cache", fallback, custom,
                v => SaveLocation(custom, v, x => SetChoice(_config.RunnerCacheFolders, id, x)),
                note ?? (shared && custom == null ? "Shared cache" : "Includes pipelines"), (!shared && !external) || custom != null, external && custom == null));
        }

        foreach (var p in SourceProfiles)
        {
            if (p.IsCustom && string.IsNullOrWhiteSpace(p.GitUrl) && !RunnerService.SourceFolders.ContainsKey(p.Id)
                && !_config.RunnerCacheFolders.ContainsKey(p.Id) && !Directory.Exists(RunnerService.SourceDir(p))) continue;
            choices.Add(new(p.Id, FolderKind.Source, p.Name, RunnerService.DefaultSourceDir(p),
                RunnerService.SourceFolders.GetValueOrDefault(p.Id), v => SaveSourceFolder(p, v), "Source and builds"));
            var vodka = p.Id == "vodka";
            var source = RunnerService.SourceDir(p);
            var bogdy = p.Id == "victory-bogdy" && BogdyLaunch.UsesPrivateCache(source);
            var playCache = bogdy ? BogdyBuild.PlayCache(BogdyLaunch.Script(source)) : default;
            var fallback = vodka ? Path.Combine(RunnerService.VodkaRootDirectory, "cache")
                : bogdy ? Path.Combine(BogdyLaunch.Home, playCache.Name) : RunnerService.PipelineCacheDir;
            var key = RunnerCache.SourceKey(p.Id);
            if (bogdy && !playCache.Selectable)
                choices.Add(new(p.Id, FolderKind.Cache, "Cache", fallback, null, null, "PLAY_AMD.ps1", External: true));
            else if (VodkaOption(p, key) is { } option)
                choices.Add(new(p.Id, FolderKind.Cache, "Cache", VodkaOptionPath(p, option) ?? "", null, null,
                    "Launch Options", External: true));
            else
                AddCache(p.Id, fallback, shared: !vodka && !bogdy);
        }

        AddCache(RunnerCache.MiniXs, Path.Combine(MiniXsService.Dir, "cache"));
        AddCache(RunnerCache.ReVIctory, Path.Combine(ReVIctoryLocalFolder, "cache"));
        AddDarnerLocations();
        foreach (var runner in Enum.GetValues<CnfRunner>())
            AddCnfCacheLocations(choices, runner);
        return choices;

        void AddDarnerLocations()
        {
            var darner = DarnerFolders.Read(_config.NvidiaFolder);
            var version = (_config.NvidiaTag ?? "").TrimStart('v').Split('-')[0];
            var known = Version.TryParse(version, out var installed);
            var home = darner.ChosenHome ?? DarnerFolders.DefaultHome;
            // Darner v2026.12.10.01, crates/darner-core/src/config.rs:28 changed the default to cache-next.
            var next = known ? installed! >= new Version(2026, 12, 10, 1)
                : Directory.Exists(Path.Combine(home, "cache-next")) || !Directory.Exists(Path.Combine(home, "cache"));
            var darnerDefault = darner.Cache ?? Path.Combine(home, next ? "cache-next" : "cache");
            if (darner.MovePending || darner.ChosenHome == null)
                choices.Add(new(RunnerCache.Darner, FolderKind.Cache, "Cache", darnerDefault, null, null, "Darner F1", External: true));
            else
            {
                // v2026.12.08.01, apps/darner/src/run.rs:760-765,2859-2868 added the pipeline override.
                var separate = !known || installed! >= new Version(2026, 12, 8, 1);
                AddCache(RunnerCache.Darner, darnerDefault, note: separate ? "Darner" : "Includes pipelines", external: darner.Cache != null);
                if (separate)
                {
                    var cache = choices[^1].Folder;
                    try
                    {
                        var external = Environment.GetEnvironmentVariable("DARNER_PIPELINE_CACHE_DIR");
                        var title = darner.Data == null ? null : Path.Combine(darner.Data, "7952987A");
                        var requested = !string.IsNullOrWhiteSpace(external) ? external : PipelineSetting(title).Path;
                        var defaultPath = requested ?? Path.Combine(cache, "pipelines");
                        var inherited = requested != null && string.IsNullOrWhiteSpace(_config.DarnerPipelineFolder);
                        choices.Add(new(RunnerCache.Darner, FolderKind.Pipelines, "Pipeline Cache", defaultPath,
                            _config.DarnerPipelineFolder, v => SaveLocation(_config.DarnerPipelineFolder, v, x => _config.DarnerPipelineFolder = x),
                            AllowMove: !inherited, External: inherited));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        choices.Add(new(RunnerCache.Darner, FolderKind.Pipelines, "Pipeline Cache", "", null, null, ex.Message));
                    }
                }
            }
        }
    }

    private static (string? Path, string? Original) PipelineSetting(string? title)
    {
        if (title == null) return (null, null);
        var file = Path.Combine(title, "settings.ini");
        if (!File.Exists(file)) return (null, null);
        var stored = ReadCnfRows(file).LastOrDefault(r => r.Section == "layer" && r.Key == "pipeline_cache_dir")?.Value;
        var path = stored?.Trim('"');
        return (string.IsNullOrWhiteSpace(path) || path.Equals("default", StringComparison.OrdinalIgnoreCase) ? null : path, stored);
    }

    private static void AddCnfCacheLocations(List<Location> choices, CnfRunner runner)
    {
        var group = runner.ToString();
        var root = CnfFolderFor(runner);
        var fallback = Path.Combine(root, "cache");
        try
        {
            var supportsOverrides = runner is CnfRunner.Community or CnfRunner.Amd;
            var file = supportsOverrides ? CnfCacheFile.Open(root) : null;
            var title = CnfTitleFolderFor(runner);
            var (setting, stored) = PipelineSetting(title);
            var custom = file?.Get(CnfCacheFile.Cache);
            var pipelines = file?.Get(CnfCacheFile.Pipelines);
            var cache = string.IsNullOrWhiteSpace(custom) ? fallback : custom;
            if (file == null)
                choices.Add(new(group, FolderKind.Cache, "Cache", fallback, null, null, "Follows runner folder"));
            else
                choices.Add(new(group, FolderKind.Cache, "Cache", fallback, custom, v => file.Save(CnfCacheFile.Cache, v), "user.env"));

            // Edit the active setting. Removing a package override exposes any title path,
            // which can then be changed or reset independently from the same row.
            var defaultPipelines = Path.Combine(cache, "pipelines");
            if (file != null && (!string.IsNullOrWhiteSpace(pipelines) || setting == null))
                choices.Add(new(group, FolderKind.Pipelines, "Pipeline Cache", setting ?? defaultPipelines, pipelines,
                    v => file.Save(CnfCacheFile.Pipelines, v), "user.env"));
            else if (title != null && stored != null)
                choices.Add(new(group, FolderKind.Pipelines, "Pipeline Cache", defaultPipelines, setting,
                    v =>
                    {
                        if (v.IndexOfAny([';', '#']) >= 0) throw new IOException("The path cannot contain ; or # in settings.ini.");
                        var ini = Path.Combine(title, "settings.ini");
                        FolderTransfer.CheckPath(ini);
                        CnfIni.Save(ini, "layer", "pipeline_cache_dir", v.Length == 0 ? "default" : v, stored);
                    }, "settings.ini"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            choices.Add(new(group, FolderKind.Cache, "Cache", "", null, null, ex.Message, External: true));
        }
    }

    private bool _changingLocation;

    private bool CanChangeLocation()
    {
        if (IsEnabled && !LauncherBusy && !Progress.IsIndeterminate) return true;
        LocBox.Show("Wait for the current operation or game to finish.", "Folders",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private static bool SameFolder(string? a, string? b) =>
        string.Equals(a?.TrimEnd('\\', '/'), b?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private void ValidateLocation(Location choice, string path)
    {
        var folder = FolderMigration.Full(path);
        var root = choice.Kind == FolderKind.Runners;
        // Only the sources subfolder is managed. The parent can hold unrelated files, including config.json.
        if (root) folder = FolderMigration.Full(Path.Combine(folder, "sources"));
        var source = choice.Kind is FolderKind.Source or FolderKind.Runners;
        var managed = source && AtOrUnder(folder, Path.Combine(Paths.Root, "sources"));
        var normalCache = choice.IsCache && !choice.External && SameFolder(folder, choice.Default);
        var miniCache = normalCache && choice.Group == RunnerCache.MiniXs
            && SameFolder(folder, Path.Combine(MiniXsService.Dir, "cache"));
        if (ProtectedStoragePathCore(folder, miniCache))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
        if ((!managed && AtOrUnder(folder, Paths.Root)) ||
            (AtOrUnder(folder, AppContext.BaseDirectory) && !(Paths.IsPortable && AtOrUnder(folder, Paths.DataHome))))
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");

        var owners = new[] { CnfOriginalFolder, CnfCommunityFolder, CnfAmdFolder, CnfGimzzyFolder,
            RunnerService.VodkaRootDirectory, FoxHoundRoot, ReVIctoryLocalFolder, DarnerFolders.DefaultHome,
            MiniXsService.Dir, BogdyLaunch.Home, Path.Combine(Paths.DataHome, "victory") };
        foreach (var owner in owners)
        {
            if (!FolderMigration.Overlap(folder, owner)) continue;
            if (normalCache && InCacheTree(folder, owner)) continue;
            throw new IOException("Choose a dedicated folder outside your game, saves and settings.");
        }
        foreach (var other in Locations())
        {
            if (other.Kind == FolderKind.Runners || (choice.Kind == other.Kind && choice.Group == other.Group)) continue;
            if (root && other.Kind == FolderKind.Source && !other.IsCustom) continue;
            if (choice.Kind == FolderKind.SharedCache && other.Kind == FolderKind.Cache && !other.IsCustom
                && SameFolder(other.Folder, RunnerService.PipelineCacheDir)) continue;
            // Only the implicit pipelines child follows its parent cache. An independently
            // configured directory must never be swept up by a move of its parent.
            if (other.Group == choice.Group)
            {
                if (choice.Kind == FolderKind.Pipelines && other.Kind == FolderKind.Cache && normalCache
                    && SameFolder(folder, Path.Combine(other.Folder, "pipelines"))) continue;
                if (choice.Kind == FolderKind.Cache && other.Kind == FolderKind.Pipelines && !other.IsCustom
                    && !other.External && SameFolder(other.Folder, Path.Combine(folder, "pipelines"))) continue;
            }
            if (FolderMigration.Overlap(other.Folder, folder))
                throw new IOException("Another runner or cache already uses this folder: " + other.Folder);
        }
    }

    private List<FolderMigration.Part> LocationParts(Location choice, string target)
    {
        ValidateLocation(choice, choice.Folder);
        if (choice.Kind != FolderKind.Runners) return [new(choice.Folder, target)];
        var parts = new List<FolderMigration.Part>();
        foreach (var p in SourceProfiles.Where(p => !RunnerService.SourceFolders.ContainsKey(p.Id)))
        {
            var dir = RunnerService.SourceDir(p);
            if (Directory.Exists(dir)) parts.Add(new(dir, Path.Combine(target, "sources", p.Id)));
        }
        return parts;
    }

    private async Task<List<RunnerProfile>> CheckSourceSelectionAsync(Location choice, string target)
    {
        List<RunnerProfile> changed = choice.Kind switch
        {
            FolderKind.Source => [SourceProfiles.Single(p => p.Id == choice.Group)],
            FolderKind.Runners => SourceProfiles.Where(p => !RunnerService.SourceFolders.ContainsKey(p.Id)).ToList(),
            _ => []
        };
        if (changed.Count == 0) return changed;
        _changingLocation = true;
        try
        {
            foreach (var profile in changed)
            {
                var dir = choice.Kind == FolderKind.Source ? target : Path.Combine(target, "sources", profile.Id);
                if (!File.Exists(dir) && !Directory.Exists(dir)) continue;
                if (await RunnerService.SourceFolderProblemAsync(profile, dir) is { } problem)
                    throw new IOException(problem);
            }
            return changed;
        }
        finally { _changingLocation = false; }
    }

    private async void ChangeLocation(Location choice, bool move, bool reset)
    {
        if (choice.Save == null || !CanChangeLocation()) return;
        try
        {
            var picked = reset ? choice.Default : PickFolder("Choose folder", choice.Folder);
            if (picked == null || (!reset && SameFolder(choice.Folder, picked))) return;
            var target = reset ? picked : FolderMigration.Full(picked);
            if (move || (!reset && !SameFolder(target, choice.Default))) ValidateLocation(choice, target);
            var changed = await CheckSourceSelectionAsync(choice, target);
            var current = Locations().SingleOrDefault(x => x.Group == choice.Group && x.Kind == choice.Kind);
            if (current?.Save == null || current.Note != choice.Note || !SameFolder(current.Folder, choice.Folder)
                || !SameFolder(current.Default, choice.Default))
                throw new IOException("The folder changed. Refresh Folders and try again.");
            var value = reset || SameFolder(target, choice.Default) ? "" : target;
            var parts = move ? LocationParts(choice, target) : [];
            var text = choice.IsCache ? CacheTitle(choice) : Localizer.T(choice.Label);
            if (choice.Note is "user.env" or "settings.ini") text += " · " + choice.Note;
            void Save()
            {
                if (move || choice.Kind is not (FolderKind.Runners or FolderKind.Source))
                {
                    current.Save(value);
                    return;
                }
                // Reconnecting to an existing tree must not report the build from the old tree.
                var versions = _config.InstalledVersions;
                var previous = changed.Where(p => versions.ContainsKey(p.Id)).ToDictionary(p => p.Id, p => versions[p.Id]);
                foreach (var id in previous.Keys) versions.Remove(id);
                try { current.Save(value); }
                catch
                {
                    foreach (var item in previous) versions[item.Key] = item.Value;
                    throw;
                }
            }
            if (!ApplyLocation(text, choice.Folder, target, parts, Save)) return;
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

    private bool ConfirmLocation(string label, string prompt, string paths)
    {
        var win = NewDialog("Folders", 560, 260);
        win.SizeToContent = SizeToContent.Height;
        win.ResizeMode = ResizeMode.NoResize;
        var yes = new Button { Content = "Yes", Style = (Style)FindResource("PatriotRedButton"),
            Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0) };
        var no = new Button { Content = "No", Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(18, 8, 18, 8), IsDefault = true, IsCancel = true };
        yes.Click += (_, _) => win.DialogResult = true;
        var text = new TextBox { Text = paths, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0),
            Style = (Style)FindResource("FolderPathBox"), Foreground = Themed("Text.Secondary") };
        win.Content = DialogLayout(new UIElement[] { Txt(label, 15, "Text.Heading"), Txt(prompt),
            new ScrollViewer { Content = text, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } }, yes, no);
        win.Loaded += (_, _) => no.Focus();
        return win.ShowDialog() == true;
    }

    private bool ApplyLocation(string label, string from, string to, List<FolderMigration.Part> parts, Action save)
    {
        if (!CanChangeLocation()) return false;
        var prompt = parts.Count > 0
            ? Localizer.T("Move these files and use the new folder?")
            : Localizer.T("Use this folder? No files will be moved or deleted.");
        var paths = parts.Count > 0
            ? string.Join("\n\n", parts.Select(p => p.From + "\n→ " + p.To))
            : (from.Length == 0 ? Localizer.T("Default") : from) + "\n→ " + (to.Length == 0 ? Localizer.T("Default") : to);
        if (to.Length == 0) prompt = Localizer.T("Reset path") + "?";
        if (!ConfirmLocation(label, prompt, paths) || !CanChangeLocation()) return false;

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
