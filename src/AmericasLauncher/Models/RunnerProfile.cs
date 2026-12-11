// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace AmericasLauncher.Models;

public enum RunnerHealthState
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    Broken
}

public sealed class Dependency
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>winget package id, e.g. "Git.Git".</summary>
    [JsonPropertyName("wingetId")] public string WingetId { get; set; } = "";

    /// <summary>"command:&lt;exe&gt;" (found via PATH) or "vsbuildtools".</summary>
    [JsonPropertyName("check")] public string Check { get; set; } = "";

    /// <summary>Optional installer arguments passed through winget's --override.</summary>
    [JsonPropertyName("wingetOverride")] public string? WingetOverride { get; set; }
}

/// <summary>One recommended environment variable of a runner, with what it does.</summary>
public sealed class RecommendedSetting
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("desc")] public string Description { get; set; } = "";
}

/// <summary>The settings a runner's own project recommends for one kind of graphics card.</summary>
public sealed class RecommendedPreset
{
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";

    /// <summary>Arguments added after the runner's own launch arguments.</summary>
    [JsonPropertyName("args")] public string Args { get; set; } = "";

    [JsonPropertyName("env")] public List<RecommendedSetting> Env { get; set; } = new();
}

public sealed class RunnerProfile : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private RunnerHealthState _healthState = RunnerHealthState.NotInstalled;

    [JsonIgnore]
    public RunnerHealthState HealthState
    {
        get => _healthState;
        set
        {
            if (_healthState == value) return;
            _healthState = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HealthState)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusColor)));
        }
    }

    [JsonIgnore]
    public string StatusColor => HealthState switch
    {
        RunnerHealthState.UpToDate => "#4ADE80",        // Green: Color.Success in the theme
        RunnerHealthState.Broken => "#F87171",          // Red: Color.Danger in the theme
        RunnerHealthState.UpdateAvailable => "#F0C850", // Yellow: Color.Warning in the theme
        _ => "#0F172A"                                  // Black (Not Installed)
    };
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    private string _name = "";

    [JsonPropertyName("name")]
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    /// <summary>The three Custom Runner slots plus user-registered custom runners.</summary>
    [JsonIgnore]
    public bool IsCustom => Id.StartsWith("custom", StringComparison.OrdinalIgnoreCase);
    /// <summary>Starred on the Launch page (from AppConfig.FavoriteRunnerIds; set when the list is built).</summary>
    private bool _isFavorite;

    [JsonIgnore]
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
        }
    }

    /// <summary>The "Add Custom Runner" entry at the end of the Launch list: not a runner, never selected.</summary>
    public const string AddCustomItemId = "__add_custom";

    [JsonIgnore] public bool IsAddItem => Id == AddCustomItemId;

    /// <summary>
    /// Darner, FoxHound and ReVIctory: listed on the Launch page too, but installed, started and set up by their own
    /// pages (Launch > Darner / FoxHound / ReVIctory). The generic runner code (git, build, launch) skips them.
    /// </summary>
    [JsonIgnore] public bool IsPageRunner => Id.Equals("nvidia", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("foxhound", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("revictory", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsUserDefined { get; set; }

    [JsonPropertyName("group")] public string Group { get; set; } = "launch";
    [JsonPropertyName("delivery")] public RunnerDeliveryKind Delivery { get; set; } = RunnerDeliveryKind.GitBuild;

    private string _gitUrl = "";
    [JsonPropertyName("gitUrl")]
    public string GitUrl
    {
        get => _gitUrl;
        set => _gitUrl = value ?? "";
    }

    [JsonPropertyName("repoUrl")]
    public string RepoUrl
    {
        get => string.IsNullOrWhiteSpace(_gitUrl) ? "" : _gitUrl;
        set { if (!string.IsNullOrWhiteSpace(value)) _gitUrl = value; }
    }

    /// <summary>Shows a "New" badge beside the name on the Launch page.</summary>
    [JsonPropertyName("isNew")] public bool IsNew { get; set; }

    [JsonPropertyName("branch")] public string? Branch { get; set; }
    [JsonPropertyName("dependencies")] public List<Dependency> Dependencies { get; set; } = new();

    /// <summary>Commands run (via cmd.exe) inside the cloned source folder.</summary>
    [JsonPropertyName("buildCommands")] public List<string> BuildCommands { get; set; } = new();

    /// <summary>Path of the built executable, relative to the source folder.</summary>
    [JsonPropertyName("exe")] public string Exe { get; set; } = "";

    [JsonPropertyName("release")] public ReleaseSourceSpec? Release { get; set; }
    [JsonPropertyName("launch")] public RunnerLaunchSpec? Launch { get; set; }
    [JsonPropertyName("config")] public RunnerConfigSpec? Config { get; set; }
    [JsonPropertyName("healthChecks")] public RunnerHealthCheckSpec? HealthChecks { get; set; }
    [JsonPropertyName("isolation")] public RunnerIsolationSpec? Isolation { get; set; }

    /// <summary>Recommended settings by graphics card: "amd", "nvidia", or "both" when the project names no difference.</summary>
    [JsonPropertyName("recommended")] public Dictionary<string, RecommendedPreset> Recommended { get; set; } = new();

    /// <summary>The preset for the chosen graphics card ("amd" or "nvidia"); the "both" preset when there is no card-specific one.</summary>
    public RecommendedPreset? PresetFor(string gpu) =>
        Recommended.TryGetValue(gpu, out var p) ? p : Recommended.TryGetValue("both", out var b) ? b : null;

    /// <summary>The card the runner is best with, from its "Best with ..." note; AMD when unknown.</summary>
    [JsonIgnore] public string DefaultGpu =>
        (Notes ?? "").Contains("Nvidia", StringComparison.OrdinalIgnoreCase) ? "nvidia" : "amd";

    /// <summary>Arguments for the built executable. Supports {gameFolder} and {gameExe}.</summary>
    [JsonPropertyName("launchArgs")] public string LaunchArgs { get; set; } = "";

    /// <summary>True when the runner can choose between Xbox Series S and Series X (manifest strategy or VIctory/XCL heuristic).</summary>
    [JsonIgnore] public bool SupportsConsole =>
        Launch is { ConsoleStrategy: not ConsoleStrategy.None } || UsesConsoleEnv || LaunchArgs.Contains("--execute");

    /// <summary>XCL picks the console from the XCL_DEVICE_TYPE environment variable; VIctory forks use --console.</summary>
    [JsonIgnore] public bool UsesConsoleEnv =>
        Launch?.ConsoleStrategy == ConsoleStrategy.Env || string.Equals(Id, "xcl", StringComparison.OrdinalIgnoreCase);

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>Synchronizes legacy top-level properties with v2 nested spec objects.</summary>
    public void Normalize()
    {
        if (Launch != null)
        {
            if (string.IsNullOrWhiteSpace(Exe) && !string.IsNullOrWhiteSpace(Launch.Exe))
                Exe = Launch.Exe;
            else if (string.IsNullOrWhiteSpace(Launch.Exe) && !string.IsNullOrWhiteSpace(Exe))
                Launch.Exe = Exe;

            if (string.IsNullOrWhiteSpace(LaunchArgs) && !string.IsNullOrWhiteSpace(Launch.Args))
                LaunchArgs = Launch.Args;
            else if (string.IsNullOrWhiteSpace(Launch.Args) && !string.IsNullOrWhiteSpace(LaunchArgs))
                Launch.Args = LaunchArgs;
        }
    }

    public override string ToString() => Name;
}
