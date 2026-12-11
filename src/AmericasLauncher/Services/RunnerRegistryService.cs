// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Loads built-in runner manifests (v1 array or v2 object) and merges unlimited user-defined
/// runners from %LOCALAPPDATA%\AmericasLauncher\custom-runners.json.
/// </summary>
public static partial class RunnerRegistryService
{
    public static string UserRunnersFilePath => Path.Combine(Paths.Root, "custom-runners.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_-]{0,47}$")]
    private static partial Regex ValidIdRegex();

    public static IReadOnlyList<(string Id, string Name, string DefaultRepoUrl, RunnerDeliveryKind Delivery, string Notes)> BuiltInForkTemplates { get; } =
    [
        ("longroad", "longroad", "https://github.com/longroad/VIctory", RunnerDeliveryKind.GitBuild, "Community VIctory fork (source build)."),
        ("minivi", "MiniVI", "https://github.com/MiniVI/MiniVI", RunnerDeliveryKind.GitBuild, "Lightweight VIctory fork (source build)."),
        ("larp-amd-custom", "Larp-AMD (Custom)", "https://github.com/iceboerg00/larp-amd", RunnerDeliveryKind.GitHubReleaseZip, "Prebuilt AMD CNF-Larp fork.")
    ];

    public static List<RunnerProfile> LoadProfiles(string builtInPath, string? userRunnersPath = null, bool includeUserRunners = true, Action<string>? reportError = null)
    {
        var profiles = File.Exists(builtInPath)
            ? ParseManifestJson(File.ReadAllText(builtInPath))
            : new List<RunnerProfile>();

        if (includeUserRunners) AddUserRunners(profiles, userRunnersPath, reportError);
        return profiles;
    }

    /// <summary>
    /// Appends the user's runners, skipping invalid ids and ids that are already taken. A user file that cannot be
    /// loaded goes to <paramref name="reportError"/> and adds nothing, so the launcher still starts.
    /// </summary>
    public static void AddUserRunners(List<RunnerProfile> profiles, string? userRunnersPath, Action<string>? reportError = null)
    {
        if (string.IsNullOrWhiteSpace(userRunnersPath)) return;

        List<RunnerProfile> users;
        try { users = LoadUserRunners(userRunnersPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            reportError?.Invoke(ex.Message);
            return;
        }

        var seen = new HashSet<string>(profiles.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var user in users)
        {
            if (!ValidateRunnerId(user.Id) || !seen.Add(user.Id)) continue;
            user.IsUserDefined = true;
            user.Normalize();
            profiles.Add(user);
        }
    }

    /// <summary>
    /// The user's runners; empty when there is no file. Never returns empty for a file it cannot load, because the
    /// next save would overwrite it: an unreadable file throws and stays put, a malformed one is renamed first.
    /// </summary>
    /// <exception cref="InvalidDataException">The file was malformed and is now a .corrupt.*.bak file.</exception>
    public static List<RunnerProfile> LoadUserRunners(string userRunnersPath)
    {
        if (!File.Exists(userRunnersPath)) return new List<RunnerProfile>();
        var json = File.ReadAllText(userRunnersPath);
        try
        {
            var list = ParseManifestJson(json);

            // ParseManifestJson skips what it does not understand; here a skipped entry would be lost on save.
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            var array = doc.RootElement;
            if (array.ValueKind == JsonValueKind.Object && array.TryGetProperty("runners", out var runners))
                array = runners;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() != list.Count)
                throw new InvalidDataException("not a runner list, or an entry has no id");

            foreach (var p in list) p.IsUserDefined = true;
            return list;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
        {
            var backup = $"{userRunnersPath}.corrupt.{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.bak";
            File.Move(userRunnersPath, backup);
            throw new InvalidDataException($"Your custom runner list is damaged and was kept as {backup}\n\n{ex.Message}", ex);
        }
    }

    public static List<RunnerProfile> ParseManifestJson(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        JsonElement array;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            array = doc.RootElement;
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                 doc.RootElement.TryGetProperty("runners", out var runnersEl) &&
                 runnersEl.ValueKind == JsonValueKind.Array)
        {
            array = runnersEl;
        }
        else
        {
            return new List<RunnerProfile>();
        }

        var result = new List<RunnerProfile>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var profile = DeserializeProfileWithShorthands(item);
            if (profile == null || string.IsNullOrWhiteSpace(profile.Id)) continue;
            profile.Normalize();
            result.Add(profile);
        }

        return result;
    }

    public static bool ValidateRunnerId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        if (id.Contains("..", StringComparison.Ordinal)) return false;
        return ValidIdRegex().IsMatch(id);
    }

    public static string NormalizeRepoUrl(string? rawUrl)
    {
        var trimmed = (rawUrl ?? "").Trim().TrimEnd('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Repository URL must be a valid https:// URL.", nameof(rawUrl));

        return trimmed;
    }

    public static string? TryExtractOwnerRepo(string repoUrl)
    {
        if (!Uri.TryCreate(repoUrl, UriKind.Absolute, out var uri)) return null;
        var segs = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length < 2) return null;
        return $"{segs[0]}/{segs[1]}";
    }

    public static RunnerProfile CreateFromRepoUrl(
        string name,
        string repoUrl,
        RunnerDeliveryKind delivery = RunnerDeliveryKind.GitBuild,
        string? id = null)
    {
        var cleanUrl = NormalizeRepoUrl(repoUrl);
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Custom Fork" : name.Trim();
        var cleanId = string.IsNullOrWhiteSpace(id) ? SlugifyId(cleanName) : id.Trim().ToLowerInvariant();
        if (!ValidateRunnerId(cleanId))
            throw new ArgumentException($"Invalid runner id '{cleanId}'. Use letters, digits, '-' or '_'.", nameof(id));

        var ownerRepo = TryExtractOwnerRepo(cleanUrl) ?? "";
        var profile = new RunnerProfile
        {
            Id = cleanId,
            Name = cleanName.Length > 48 ? cleanName[..48] : cleanName,
            Group = "launch",
            Delivery = delivery,
            GitUrl = cleanUrl,
            IsUserDefined = true,
            Notes = delivery == RunnerDeliveryKind.GitBuild ? "User custom source runner" : "User custom release runner"
        };

        if (delivery == RunnerDeliveryKind.GitBuild)
        {
            profile.Dependencies = DefaultRustBuildDependencies();
            profile.BuildCommands =
            [
                "rustup toolchain install stable-x86_64-pc-windows-msvc --profile minimal",
                "cargo +stable-x86_64-pc-windows-msvc build --release --workspace"
            ];
            profile.Exe = @"target\release\victory.exe";
            profile.LaunchArgs = "run \"{gameExe}\" --execute";
            profile.Launch = new RunnerLaunchSpec
            {
                Mode = RunnerLaunchMode.ExeArgs,
                Exe = profile.Exe,
                Args = profile.LaunchArgs,
                ConsoleStrategy = ConsoleStrategy.Flag
            };
        }
        else
        {
            var isGitea = cleanUrl.Contains("gtahub.st", StringComparison.OrdinalIgnoreCase) ||
                          delivery == RunnerDeliveryKind.GiteaReleaseZip;
            profile.Dependencies = [new Dependency { Name = "Git", WingetId = "Git.Git", Check = "command:git" }];
            profile.Exe = delivery == RunnerDeliveryKind.GitHubReleaseExe ? "victory.exe" : @"bin\larp.exe";
            profile.Release = new ReleaseSourceSpec
            {
                Provider = isGitea ? "gitea" : "github",
                OwnerRepo = ownerRepo,
                AssetInclude = delivery == RunnerDeliveryKind.GitHubReleaseExe ? ["*.exe"] : ["*.zip"],
                AssetExclude = ["*update*"],
                VerifySha256Digest = true
            };
        }

        profile.Config = new RunnerConfigSpec
        {
            Format = "ini",
            OptionsFile = "options.ini",
            SupportsStreamBudget = true,
            SupportsWaveLanes = true,
            SupportsRtToggle = true
        };
        profile.HealthChecks = new RunnerHealthCheckSpec
        {
            RequiredGameFiles = ["game_scarlett_master.exe"],
            AdvisoryGameFiles = ["ttdb_graphics.ttpf", "MicrosoftGame.config"]
        };
        profile.Isolation = new RunnerIsolationSpec();
        profile.Normalize();
        return profile;
    }

    public static void AddOrUpdateUserRunner(string userRunnersPath, RunnerProfile profile)
    {
        if (!ValidateRunnerId(profile.Id))
            throw new ArgumentException($"Invalid runner id '{profile.Id}'.");

        var list = LoadUserRunners(userRunnersPath);
        profile.IsUserDefined = true;
        profile.Normalize();
        var idx = list.FindIndex(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list[idx] = profile;
        else list.Add(profile);

        SaveUserRunners(userRunnersPath, list);
    }

    public static bool RemoveUserRunner(string userRunnersPath, string id)
    {
        var list = LoadUserRunners(userRunnersPath);
        var removed = list.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed) SaveUserRunners(userRunnersPath, list);
        return removed;
    }

    public static void SaveUserRunners(string userRunnersPath, IReadOnlyList<RunnerProfile> runners)
    {
        var dir = Path.GetDirectoryName(userRunnersPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var doc = new RunnerManifestDocument { SchemaVersion = 2, Runners = runners.ToList() };
        var temp = $"{userRunnersPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(doc, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, userRunnersPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best effort */ }
        }
    }

    public static List<Dependency> DefaultRustBuildDependencies() =>
    [
        new Dependency { Name = "Git", WingetId = "Git.Git", Check = "command:git" },
        new Dependency
        {
            Name = "Visual Studio Build Tools (C++)",
            WingetId = "Microsoft.VisualStudio.2022.BuildTools",
            Check = "vsbuildtools",
            WingetOverride = "--wait --passive --norestart --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
        },
        new Dependency { Name = "Rust (rustup)", WingetId = "Rustlang.Rustup", Check = "command:rustup" }
    ];

    private static RunnerProfile? DeserializeProfileWithShorthands(JsonElement item)
    {
        // Support string shorthand dependencies (e.g. ["git", "vsbuildtools", "rustup"]) alongside full Dependency objects.
        if (item.TryGetProperty("dependencies", out var depsEl) && depsEl.ValueKind == JsonValueKind.Array &&
            depsEl.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String))
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(item.GetRawText(), JsonOptions)!;
            var expanded = new List<Dependency>();
            foreach (var d in depsEl.EnumerateArray())
            {
                if (d.ValueKind == JsonValueKind.String)
                {
                    var key = d.GetString()?.Trim().ToLowerInvariant();
                    if (key == "git") expanded.Add(new Dependency { Name = "Git", WingetId = "Git.Git", Check = "command:git" });
                    else if (key == "vsbuildtools") expanded.Add(DefaultRustBuildDependencies()[1]);
                    else if (key == "rustup") expanded.Add(DefaultRustBuildDependencies()[2]);
                }
                else if (d.ValueKind == JsonValueKind.Object)
                {
                    var dep = JsonSerializer.Deserialize<Dependency>(d.GetRawText(), JsonOptions);
                    if (dep != null) expanded.Add(dep);
                }
            }
            dict["dependencies"] = JsonSerializer.SerializeToElement(expanded, JsonOptions);
            return JsonSerializer.Deserialize<RunnerProfile>(JsonSerializer.Serialize(dict, JsonOptions), JsonOptions);
        }

        return JsonSerializer.Deserialize<RunnerProfile>(item.GetRawText(), JsonOptions);
    }

    private static string SlugifyId(string name)
    {
        var sb = new StringBuilder("user-");
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
            else if (c == ' ') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length <= 5) slug = "user-" + Guid.NewGuid().ToString("N")[..6];
        return slug.Length > 48 ? slug[..48] : slug;
    }
}
