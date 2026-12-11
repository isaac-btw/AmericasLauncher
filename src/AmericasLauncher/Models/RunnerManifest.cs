// SPDX-License-Identifier: GPL-2.0-only
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmericasLauncher.Models;

[JsonConverter(typeof(KebabEnumConverter<RunnerDeliveryKind>))]
public enum RunnerDeliveryKind
{
    GitBuild,
    GitHubReleaseExe,
    GitHubReleaseZip,
    GiteaReleaseZip
}

[JsonConverter(typeof(KebabEnumConverter<RunnerLaunchMode>))]
public enum RunnerLaunchMode
{
    ExeArgs,
    CmdScript
}

[JsonConverter(typeof(KebabEnumConverter<ConsoleStrategy>))]
public enum ConsoleStrategy
{
    None,
    Flag,
    Env,
    Script
}

public sealed class ReleaseSourceSpec
{
    [JsonPropertyName("provider")] public string Provider { get; set; } = "github";
    [JsonPropertyName("siteUrl")] public string SiteUrl { get; set; } = "";
    [JsonPropertyName("ownerRepo")] public string OwnerRepo { get; set; } = "";
    [JsonPropertyName("assetInclude")] public List<string> AssetInclude { get; set; } = new();
    [JsonPropertyName("assetExclude")] public List<string> AssetExclude { get; set; } = new();
    [JsonPropertyName("updateAssetSuffix")] public string? UpdateAssetSuffix { get; set; }
    [JsonPropertyName("verifySha256Digest")] public bool VerifySha256Digest { get; set; } = true;
    [JsonPropertyName("keepPathsOnUpdate")] public List<string> KeepPathsOnUpdate { get; set; } = new();
}

public sealed class RunnerLaunchSpec
{
    [JsonPropertyName("mode")] public RunnerLaunchMode Mode { get; set; } = RunnerLaunchMode.ExeArgs;
    [JsonPropertyName("exe")] public string Exe { get; set; } = "";
    [JsonPropertyName("args")] public string Args { get; set; } = "";
    [JsonPropertyName("seriesXScript")] public string SeriesXScript { get; set; } = "";
    [JsonPropertyName("seriesSScript")] public string SeriesSScript { get; set; } = "";
    [JsonPropertyName("configureScript")] public string ConfigureScript { get; set; } = "";
    [JsonPropertyName("consoleStrategy")] public ConsoleStrategy ConsoleStrategy { get; set; } = ConsoleStrategy.None;
    [JsonPropertyName("consoleEnvVar")] public string ConsoleEnvVar { get; set; } = "XCL_DEVICE_TYPE";
}

public sealed class RunnerConfigSpec
{
    [JsonPropertyName("format")] public string Format { get; set; } = "ini";
    [JsonPropertyName("settingsFile")] public string SettingsFile { get; set; } = "";
    [JsonPropertyName("optionsFile")] public string OptionsFile { get; set; } = "options.ini";
    [JsonPropertyName("supportsStreamBudget")] public bool SupportsStreamBudget { get; set; }
    [JsonPropertyName("supportsWaveLanes")] public bool SupportsWaveLanes { get; set; }
    [JsonPropertyName("supportsRtToggle")] public bool SupportsRtToggle { get; set; }
}

public sealed class RunnerHealthCheckSpec
{
    [JsonPropertyName("requiredGameFiles")] public List<string> RequiredGameFiles { get; set; } = new();
    [JsonPropertyName("advisoryGameFiles")] public List<string> AdvisoryGameFiles { get; set; } = new();
    [JsonPropertyName("requiredRunnerFiles")] public List<string> RequiredRunnerFiles { get; set; } = new();
}

public sealed class RunnerIsolationSpec
{
    [JsonPropertyName("cacheRelativeDir")] public string CacheRelativeDir { get; set; } = "cache";
    [JsonPropertyName("cacheEnvVar")] public string CacheEnvVar { get; set; } = "VICTORY_CACHE_DIR";
    [JsonPropertyName("savesBaseDir")] public string SavesBaseDir { get; set; } = "data";
}

public sealed class RunnerInstallRecord
{
    [JsonPropertyName("folder")] public string Folder { get; set; } = "";
    [JsonPropertyName("tag")] public string Tag { get; set; } = "";
    [JsonPropertyName("commit")] public string Commit { get; set; } = "";
    [JsonPropertyName("installedUtc")] public DateTimeOffset? InstalledUtc { get; set; }
}

public sealed class RunnerManifestDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = 2;
    [JsonPropertyName("runners")] public List<RunnerProfile> Runners { get; set; } = new();
}

public sealed class KebabEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var num) && Enum.IsDefined(typeof(TEnum), num))
            return (TEnum)Enum.ToObject(typeof(TEnum), num);

        var raw = reader.GetString() ?? "";
        var normalized = raw.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);
        if (Enum.TryParse<TEnum>(normalized, ignoreCase: true, out var parsed))
            return parsed;

        return default;
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        var name = value.ToString();
        var sb = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c)) sb.Append('-');
            sb.Append(char.ToLowerInvariant(c));
        }
        writer.WriteStringValue(sb.ToString());
    }
}
