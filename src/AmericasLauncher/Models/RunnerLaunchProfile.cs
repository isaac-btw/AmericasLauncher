// SPDX-License-Identifier: GPL-2.0-only
using System.Text.Json.Serialization;

namespace AmericasLauncher.Models;

/// <summary>
/// Per-runner pre-launch profile synced to options.ini / settings.ini before the runner starts.
/// </summary>
public sealed class RunnerLaunchProfile
{
    /// <summary>"default", "series-x", "series-s", or "off".</summary>
    [JsonPropertyName("consoleTarget")] public string ConsoleTarget { get; set; } = "default";

    /// <summary>Optional stream_budget in MB (null = runner default).</summary>
    [JsonPropertyName("streamBudgetMb")] public int? StreamBudgetMb { get; set; }

    /// <summary>"", "32", or "64".</summary>
    [JsonPropertyName("waveLanes")] public string WaveLanes { get; set; } = "";

    /// <summary>"default", "off", "hardware", or "software".</summary>
    [JsonPropertyName("rayTracing")] public string RayTracing { get; set; } = "default";

    [JsonPropertyName("syncIniBeforeLaunch")] public bool SyncIniBeforeLaunch { get; set; } = true;

    [JsonIgnore]
    public bool HasIniOverrides =>
        (StreamBudgetMb is > 0) ||
        !string.IsNullOrWhiteSpace(WaveLanes) ||
        (!string.IsNullOrWhiteSpace(RayTracing) && !string.Equals(RayTracing, "default", StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(ConsoleTarget) && !string.Equals(ConsoleTarget, "default", StringComparison.OrdinalIgnoreCase));
}
