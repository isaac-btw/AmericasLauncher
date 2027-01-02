// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern WingVIn-style left-sidebar Game Settings dialog for Suspect (Classic &amp; Native).
/// Parses every documented setting directly from data\7952987A\settings.ini ([picture], [layer], [untested]),
/// merges built-in defaults if settings.ini is missing, and persists DLC &amp; SUSPECT_NATIVE_* env overrides.
/// </summary>
public partial class MainWindow
{
    private const string SuspectUltimateId = "9PN4LLBR8RCH";
    private const string SuspectViceCityId = "9PLVSSH8849X";

    private sealed record SuspectKeyPlacement(string TabId, string Group);

    private static readonly Dictionary<string, SuspectKeyPlacement> SuspectPlacements = new(StringComparer.OrdinalIgnoreCase)
    {
        // Display & Upscaling
        ["resolution"] = new("display", "Screen"),
        ["display_mode"] = new("display", "Screen"),
        ["frame_rate"] = new("display", "Screen"),
        ["sync_interval"] = new("display", "Screen"),
        ["pace"] = new("display", "Screen"),
        ["hdr"] = new("display", "HDR"),
        ["upscaler"] = new("display", "Upscaling"),
        ["upscaler_mode"] = new("display", "Upscaling"),
        ["upscaler_sharpening"] = new("display", "Upscaling"),
        ["upscaler_sharpener"] = new("display", "Upscaling"),
        ["dlss_preset"] = new("display", "Upscaling"),
        ["ray_reconstruction"] = new("display", "Upscaling"),
        ["rr_raw"] = new("display", "Upscaling"),
        ["rr_preset"] = new("display", "Upscaling"),
        ["neural_rendering"] = new("display", "Upscaling"),
        ["neural_rendering_scale"] = new("display", "Upscaling"),
        ["frame_generation"] = new("display", "Frame generation"),
        ["frame_generator"] = new("display", "Frame generation"),
        ["stay_under_screen"] = new("display", "Frame generation"),
        ["reflex"] = new("display", "Latency"),
        ["frame_warp"] = new("display", "Latency"),
        ["frame_warp_reach"] = new("display", "Latency"),
        ["gamma"] = new("display", "Brightness & HUD"),
        ["exposure"] = new("display", "Brightness & HUD"),
        ["color_temperature"] = new("display", "Brightness & HUD"),
        ["hud_placement"] = new("display", "Brightness & HUD"),
        ["hud_scale"] = new("display", "Brightness & HUD"),

        // World & Effects
        ["texture_detail"] = new("world", "Detail & World"),
        ["sharper_textures"] = new("world", "Detail & World"),
        ["mip_bias"] = new("world", "Detail & World"),
        ["crowd_density"] = new("world", "Detail & World"),
        ["traffic_density"] = new("world", "Detail & World"),
        ["draw_distance"] = new("world", "Detail & World"),
        ["object_detail_distance"] = new("world", "Detail & World"),
        ["texture_distance_all"] = new("world", "Detail & World"),
        ["ray_tracing"] = new("world", "Ray Tracing & Shadows"),
        ["rt_directional_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["rt_local_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["rt_lod_light_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["rt_dynamic_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["bvh_quality"] = new("world", "Ray Tracing & Shadows"),
        ["global_illumination_quality"] = new("world", "Ray Tracing & Shadows"),
        ["reflection_quality"] = new("world", "Ray Tracing & Shadows"),
        ["mirror_quality"] = new("world", "Ray Tracing & Shadows"),
        ["directional_shadow_quality"] = new("world", "Ray Tracing & Shadows"),
        ["local_shadow_quality"] = new("world", "Ray Tracing & Shadows"),
        ["shadow_soft_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["shadow_grass_shadows"] = new("world", "Ray Tracing & Shadows"),
        ["motion_blur"] = new("world", "Effects"),
        ["motion_blur_limit"] = new("world", "Effects"),
        ["motion_blur_scale"] = new("world", "Effects"),
        ["depth_of_field"] = new("world", "Effects"),
        ["vignette"] = new("world", "Effects"),
        ["aim_vignette"] = new("world", "Effects"),
        ["dark_edges"] = new("world", "Effects"),
        ["screen_overlay"] = new("world", "Effects"),
        ["lens_flare"] = new("world", "Effects"),
        ["heat_haze"] = new("world", "Effects"),
        ["weather"] = new("world", "Effects"),

        // Game & DLC
        ["language"] = new("game", "General"),
        ["first_person"] = new("game", "Camera"),
        ["first_person_fov"] = new("game", "Camera"),

        // Advanced & Layer
        ["nvapi_cvv"] = new("advanced", "Performance & Cache"),
        ["preload_workers"] = new("advanced", "Performance & Cache"),
        ["keep_graphics_pipelines"] = new("advanced", "Performance & Cache"),
        ["pipeline_cache_dir"] = new("advanced", "Performance & Cache"),
        ["scaling_mode"] = new("advanced", "Rendering"),
        ["taa"] = new("advanced", "Rendering"),
    };

    private static readonly string[] SuspectDisplayGroupOrder = ["Profile", "Screen", "HDR", "Upscaling", "Frame generation", "Latency", "Brightness & HUD"];
    private static readonly string[] SuspectWorldGroupOrder = ["Detail & World", "Ray Tracing & Shadows", "Effects"];
    private static readonly string[] SuspectControlsGroupOrder = ["PC Controls & Input"];
    private static readonly string[] SuspectGameGroupOrder = ["General", "Camera", "Owned content"];
    private static readonly string[] SuspectAdvancedGroupOrder = ["Performance & Cache", "Rendering", "Overrides", "Engine overrides"];

    // Suspect 3.3.0 PS5 Pro preset (mirrors DKSus17/Suspect launcher/src-tauri/src/native_settings.rs).
    private static readonly (string Key, string Section, string Value)[] SuspectPs5ProPreset =
    [
        ("upscaler", "picture", "dlss"),
        ("upscaler_mode", "picture", "balanced"),
        ("upscaler_sharpening", "picture", "off"),
        ("ray_reconstruction", "picture", "on"),
        ("rr_raw", "picture", "on"),
        ("frame_generation", "picture", "2x"),
        ("reflex", "picture", "boost"),
        ("ray_tracing", "picture", "hardware"),
        ("rt_directional_shadows", "untested", "low"),
        ("rt_lod_light_shadows", "untested", "on"),
        ("rt_dynamic_shadows", "untested", "on"),
        ("bvh_quality", "untested", "ultra"),
        ("global_illumination_quality", "untested", "high"),
        ("reflection_quality", "untested", "high"),
        ("mirror_quality", "untested", "high"),
        ("directional_shadow_quality", "untested", "high"),
        ("local_shadow_quality", "untested", "high"),
        ("shadow_soft_shadows", "untested", "high"),
        ("directional_screen_space_shadow_quality", "untested", "2"),
        ("shadow_alpha_shadow_quality", "untested", "high"),
        ("shadow_alpha_tinted_shadows", "untested", "on"),
        ("shadow_grass_shadows", "untested", "high"),
        ("shadow_long_shadows", "untested", "on"),
        ("shadow_particle_shadows", "untested", "on"),
    ];

    private static readonly (string Key, string Section, string Value)[] SuspectSeriesXPreset =
    [
        ("upscaler_mode", "picture", "quality"),
        ("ray_reconstruction", "picture", "default"),
        ("rr_raw", "picture", "default"),
        ("frame_generation", "picture", "off"),
        ("reflex", "picture", "default"),
        ("ray_tracing", "picture", "hardware"),
        ("rt_directional_shadows", "untested", "default"),
        ("rt_lod_light_shadows", "untested", "default"),
        ("rt_dynamic_shadows", "untested", "default"),
        ("bvh_quality", "untested", "default"),
        ("global_illumination_quality", "untested", "default"),
        ("reflection_quality", "untested", "default"),
        ("mirror_quality", "untested", "default"),
        ("directional_shadow_quality", "untested", "default"),
        ("local_shadow_quality", "untested", "default"),
        ("shadow_soft_shadows", "untested", "default"),
        ("directional_screen_space_shadow_quality", "untested", "default"),
        ("shadow_alpha_shadow_quality", "untested", "default"),
        ("shadow_alpha_tinted_shadows", "untested", "default"),
        ("shadow_grass_shadows", "untested", "default"),
        ("shadow_long_shadows", "untested", "default"),
        ("shadow_particle_shadows", "untested", "default"),
    ];

    private static readonly (string Key, string Section, string Value)[] SuspectSeriesSPreset =
    [
        ("upscaler_mode", "picture", "performance"),
        ("ray_reconstruction", "picture", "off"),
        ("rr_raw", "picture", "off"),
        ("frame_generation", "picture", "off"),
        ("reflex", "picture", "default"),
        ("ray_tracing", "picture", "off"),
        ("rt_directional_shadows", "untested", "off"),
        ("rt_lod_light_shadows", "untested", "off"),
        ("rt_dynamic_shadows", "untested", "off"),
        ("bvh_quality", "untested", "low"),
        ("global_illumination_quality", "untested", "low"),
        ("reflection_quality", "untested", "low"),
        ("mirror_quality", "untested", "low"),
        ("directional_shadow_quality", "untested", "low"),
        ("local_shadow_quality", "untested", "low"),
        ("shadow_soft_shadows", "untested", "low"),
        ("directional_screen_space_shadow_quality", "untested", "off"),
        ("shadow_alpha_shadow_quality", "untested", "low"),
        ("shadow_alpha_tinted_shadows", "untested", "off"),
        ("shadow_grass_shadows", "untested", "off"),
        ("shadow_long_shadows", "untested", "off"),
        ("shadow_particle_shadows", "untested", "off"),
    ];

    private static (string Key, string Section, string Value)[]? SuspectPresetFor(string? profile) =>
        (profile ?? "").Trim().ToLowerInvariant() switch
        {
            "ps5-pro" => SuspectPs5ProPreset,
            "series-x" => SuspectSeriesXPreset,
            "series-s" => SuspectSeriesSPreset,
            _ => null,
        };

    // Built-in core defaults if settings.ini doesn't exist yet (updated for Suspect 3.3.0).
    private static readonly IniSettingsSchema.SettingEntry[] SuspectBuiltinEntries =
    [
        new("picture", "language", "Language", "In-game menu and overlay language.", ["default", "en", "de", "fr", "pl", "tr", "zh-CN", "zh-TW", "es", "pt-BR", "ru", "it", "cs"], "default", true),
        new("picture", "resolution", "Resolution", "Output resolution (applies on next start).", ["default", "5120x2160", "5120x1440", "3840x2400", "3840x2160", "3840x1600", "3840x1200", "3840x1080", "3440x1440", "2560x1600", "2560x1440", "2560x1080", "1920x1200", "1920x1080", "1680x1050", "1664x936", "1280x800", "1280x720"], "default", true),
        new("picture", "display_mode", "Display mode", "Borderless fullscreen or windowed.", ["default", "borderless", "windowed"], "default", true),
        new("picture", "frame_rate", "Frame-rate cap", "Target frame-rate limit.", ["default", "20", "30", "40", "60", "116", "120", "138", "144", "158", "165", "224", "240", "unlimited"], "default", true),
        new("picture", "sync_interval", "Sync interval", "Present interval (1 = VSync).", ["default", "0", "1", "2", "3", "4"], "default", true),
        new("picture", "pace", "Frame pacing", "Pacing mode (auto / off / interval).", ["default", "off", "auto", "1", "2", "4"], "default", true),
        new("picture", "hdr", "HDR", "High dynamic range output (applies on next start).", ["default", "off", "on"], "default", true),
        new("picture", "upscaler", "Upscaler", "Select DLSS, FSR, or off.", ["default", "off", "dlss", "fsr"], "default", true),
        new("picture", "upscaler_mode", "Upscaler mode", "Render resolution preset.", ["default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance"], "default", true),
        new("picture", "upscaler_sharpening", "Sharpening", "Upscaler sharpening strength.", ["default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1"], "default", true),
        new("picture", "upscaler_sharpener", "Sharpener (NVIDIA)", "RCAS, CAS, or NIS sharpening filter.", ["default", "rcas", "cas", "nis"], "default", true),
        new("picture", "dlss_preset", "DLSS model preset (RTX)", "K (lighter on RTX 40), J, M, or L.", ["default", "k", "j", "m", "l"], "default", true),
        new("picture", "ray_reconstruction", "Ray Reconstruction (RTX)", "NVIDIA DLSS Ray Reconstruction.", ["default", "off", "on"], "default", true),
        new("picture", "rr_raw", "Raw reflections (RR)", "Higher-detail raw reflections for Ray Reconstruction (restart).", ["default", "off", "on"], "default", true),
        new("picture", "rr_preset", "RR preset (RTX)", "Ray Reconstruction model preset (D or E).", ["default", "d", "e"], "default", true),
        new("picture", "neural_rendering", "Neural rendering (RTX)", "Enable neural rendering if supported.", ["default", "off", "on"], "default", true),
        new("picture", "neural_rendering_scale", "Neural rendering scale", "Resolution scale for neural rendering.", ["default", "100%", "75%", "50%"], "default", true),
        new("picture", "frame_generation", "Frame generation", "Generated frame multiplier.", ["default", "off", "2x", "3x", "4x", "5x", "6x"], "default", true),
        new("picture", "frame_generator", "Frame generator", "DLSS, FSR, XeSS, or MVFG frame generation.", ["default", "dlss", "fsr", "xess", "mvfg"], "default", true),
        new("picture", "stay_under_screen", "Stay under screen rate", "Keep generated frames under display refresh rate.", ["default", "off", "on"], "default", true),
        new("picture", "reflex", "NVIDIA Reflex", "Low latency mode.", ["default", "off", "on", "boost"], "default", true),
        new("picture", "frame_warp", "NVIDIA Frame Warp", "Warps the 3D view to latest aim.", ["default", "off", "on"], "default", true),
        new("picture", "frame_warp_reach", "Frame Warp reach", "Maximum prediction reach for Frame Warp.", ["default", "1.0°", "1.5°", "1.9°", "2.5°", "3.0°", "4.0°"], "default", true),
        new("picture", "ray_tracing", "Ray tracing", "Hardware, software, or off (applies on next start).", ["default", "hardware", "software", "off"], "default", true),
        new("untested", "rt_directional_shadows", "Ray-traced sun shadows", "Quality of RT sun shadows (Suspect 3.3.0 allows above Low).", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "rt_local_shadows", "Ray-traced local shadows", "Quality of RT local light shadows.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "rt_lod_light_shadows", "RT distant light shadows", "Ray-traced shadows for distant lights.", ["default", "off", "on"], "default", true),
        new("untested", "rt_dynamic_shadows", "RT moving shadows", "Ray-traced shadows for moving objects.", ["default", "off", "on"], "default", true),
        new("untested", "global_illumination_quality", "Global illumination", "RT global illumination quality.", ["default", "low", "medium", "high"], "default", true),
        new("untested", "bvh_quality", "BVH quality", "Ray tracing acceleration structure quality.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "reflection_quality", "Reflection quality", "Quality of reflections.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "mirror_quality", "Mirror quality", "Quality of mirror reflections.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "directional_shadow_quality", "Sun shadow quality", "Quality of the sun's shadows.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "local_shadow_quality", "Local shadow quality", "Quality of local light shadows.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "shadow_soft_shadows", "Soft shadows", "Quality of soft shadows.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("untested", "shadow_grass_shadows", "Grass shadows", "Quality of grass shadows.", ["default", "low", "medium", "high", "ultra"], "default", true),
        new("picture", "texture_detail", "Texture detail", "Streamed texture resolution.", ["default", "full", "1 level down", "2 levels down"], "default", true),
        new("picture", "sharper_textures", "Sharper textures", "Extra texture sharpness.", ["default", "off", "on"], "default", true),
        new("picture", "mip_bias", "Texture mip bias", "Mip bias adjustment (applies on next start).", ["default", "off", "auto", "auto-soft", "0", "-3", "-2", "-1.5", "-1", "-0.5", "0.5", "1"], "default", true),
        new("picture", "crowd_density", "Crowd density", "Ambient pedestrian spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),
        new("picture", "traffic_density", "Traffic density", "Ambient vehicle spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),
        new("picture", "draw_distance", "Draw distance", "Scales object draw distance.", ["default", "20%", "30%", "40%", "50%", "60%", "70%", "80%", "90%", "100%", "125%", "150%"], "default", true),
        new("picture", "hud_placement", "HUD placement", "Centered or stretched to screen edges.", ["default", "centered", "screen edges"], "default", true),
        new("picture", "hud_scale", "HUD scale", "Overall HUD scaling factor.", ["default", "50%", "75%", "100%", "125%", "150%"], "default", true),
        new("picture", "exposure", "Exposure", "Overall image exposure adjustment.", ["default", "-2.0", "-1.5", "-1.0", "-0.5", "0.0", "+0.5", "+1.0", "+1.5", "+2.0"], "default", true),
        new("picture", "gamma", "Gamma", "Overall image brightness curve.", ["default", "0", "5", "10", "15", "20", "25", "30"], "default", true),
        new("picture", "color_temperature", "Color temperature", "Warm/cool image balance.", ["default", "-100%", "-50%", "-20%", "0%", "+20%", "+50%", "+100%"], "default", true),
        new("picture", "nvapi_cvv", "NVAPI CPU-Visible VRAM (CVV)", "Uses NVAPI CVV for faster uploads (applies on next start).", ["default", "off", "on"], "default", true),
        new("picture", "preload_workers", "Preload workers", "Worker threads used while preloading assets.", ["default", "2", "4", "6", "8", "12", "16"], "default", true),
        new("picture", "scaling_mode", "Scaling mode", "Internal scaling fraction.", ["default", "1/1", "1/2", "2/3", "3/4", "4/5", "5/6", "7/8", "9/10", "11/12", "14/15", "29/30"], "default", true),
        new("picture", "taa", "TAA", "Temporal anti-aliasing mode.", ["default", "0", "1", "2"], "default", true),
        new("picture", "first_person", "First-person view (F7)", "Character's view on foot and while driving.", ["default", "off", "on"], "default", true),
        new("picture", "first_person_fov", "First-person FOV", "Field of view in first-person mode.", ["default", "70", "75", "80", "85", "90", "95", "100", "105", "110", "120"], "default", true),
        new("picture", "motion_blur", "Motion blur", "Camera motion blur.", ["default", "off", "on"], "default", true),
        new("picture", "motion_blur_limit", "Motion blur limit", "Maximum blur sample distance.", ["default", "low", "medium", "high"], "default", true),
        new("picture", "motion_blur_scale", "Motion blur scale", "Intensity multiplier for motion blur.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "vignette", "Vignette", "Darkened screen corners.", ["default", "off", "on"], "default", true),
        new("picture", "aim_vignette", "Aim vignette", "Dark vignette when aiming or speeding.", ["default", "off", "on"], "default", true),
        new("picture", "depth_of_field", "Depth of field", "Depth-of-field blur.", ["default", "off", "on"], "default", true),
        new("picture", "lens_flare", "Lens flare", "Camera lens flare effects.", ["default", "off", "on"], "default", true),
        new("picture", "heat_haze", "Heat haze", "Heat shimmer distortion.", ["default", "off", "on"], "default", true),
        new("picture", "dark_edges", "Dark edges", "Top, bottom, and side darkening.", ["default", "off", "on"], "default", true),
        new("picture", "screen_overlay", "Screen overlay", "In-game status overlay.", ["default", "off", "on"], "default", true),
        new("picture", "weather", "Weather override", "Game default, rain, or varied.", ["default", "game", "rain", "varied"], "default", true),
        new("layer", "keep_graphics_pipelines", "Keep graphics pipelines", "Keep compiled graphics pipelines between starts.", ["default", "off", "on"], "default", true),
    ];

    /// <summary>Where Suspect Classic reads and writes its data. Launch Options win over the PC's variables, as they do when it starts.</summary>
    private string SuspectClassicDataDir()
    {
        var env = _launchStore.Get(RunnerIds.Suspect)?.Env;
        return SuspectPackage.ClassicDataDir(
            name => env?.TryGetValue(name, out var value) == true ? value : Environment.GetEnvironmentVariable(name),
            Path.GetDirectoryName(SuspectPackage.ExePathFor(false)) ?? SuspectPackage.ClassicDir,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    private string SuspectSettingsPath(bool native)
    {
        if (!native) return Path.Combine(SuspectClassicDataDir(), "7952987A", "settings.ini");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var alt = Path.Combine(local, "suspect-native", "data", "7952987A", "settings.ini");
        if (File.Exists(alt)) return alt;
        var primary = Path.Combine(SuspectPackage.DirFor(native), "data", "7952987A", "settings.ini");
        if (File.Exists(primary)) return primary;
        return alt;
    }

    private void ShowSuspectGameSettings(bool? forceNative = null)
    {
        var native = forceNative ?? SuspectIsNative;
        var edition = native ? "Native" : "Classic";
        var path = SuspectSettingsPath(native);

        var parsed = IniSettingsSchema.ParseFile(path);
        var seenKeys = new HashSet<string>(parsed.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
        var merged = new List<IniSettingsSchema.SettingEntry>(parsed);
        foreach (var builtin in SuspectBuiltinEntries)
            if (seenKeys.Add(builtin.Key))
                merged.Add(builtin);

        var launchOpts = _launchStore.Get(RunnerIds.Suspect);
        var curEnv = launchOpts?.Env ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Env(string k, string fb = "default") => curEnv.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fb;

        var rawOwned = Env("SUSPECT_NATIVE_OWNED", Env("SUSPECT_OWNED", ""));
        var hasUltimate = rawOwned.Contains(SuspectUltimateId, StringComparison.OrdinalIgnoreCase);
        var hasViceCity = rawOwned.Contains(SuspectViceCityId, StringComparison.OrdinalIgnoreCase);

        // Launch env controls
        var dlcUltimateBox = new CheckBox { Content = "Enabled", IsChecked = hasUltimate, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var dlcViceCityBox = new CheckBox { Content = "Enabled", IsChecked = hasViceCity, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };

        var pcControlsBox = BuildSettingsCombo(["default", "suspect", "off"], Env("SUSPECT_NATIVE_PC_CONTROLS"), "SUSPECT_NATIVE_PC_CONTROLS");
        var mnkBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_MNK"), "SUSPECT_NATIVE_MNK");
        var noPadsBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_NO_PADS"), "SUSPECT_NATIVE_NO_PADS");

        var mfgUnlockerBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_MFG_UNLOCKER"), "SUSPECT_NATIVE_MFG_UNLOCKER");
        var fgBackendBox = BuildSettingsCombo(["default", "streamline", "fsr", "xess", "mvfg"], Env("SUSPECT_NATIVE_FG_BACKEND"), "SUSPECT_NATIVE_FG_BACKEND");
        var scriptNullBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_SCRIPT_NULL"), "SUSPECT_NATIVE_SCRIPT_NULL");
        var dlcOwnedEnvBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_DLC_OWNED"), "SUSPECT_NATIVE_DLC_OWNED");
        var dlssNrRouteBox = BuildSettingsCombo(["default", "driver", "opennr"], Env("SUSPECT_DLSS_NR_ROUTE"), "SUSPECT_DLSS_NR_ROUTE — use 'opennr' for RTX 20/30/40, 'driver' for RTX 50.");
        var savedProfile = _config.SuspectConsoleProfile;
        if (savedProfile is not ("no change" or "ps5-pro" or "series-x" or "series-s"))
            savedProfile = "no change";
        var consoleProfileBox = BuildSettingsCombo(["no change", "ps5-pro", "series-x", "series-s"], savedProfile, "Select PS5 Pro, Series X, or Series S to preview and apply Suspect 3.3.0's graphics preset.");

        var displayItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Profile", BuildIniSettingRow("Console profile (3.3.0 preset)", "Pick PS5 Pro, Series X, or Series S to apply Suspect 3.3.0's official graphics & ray-tracing preset when saving.", consoleProfileBox, "ps5 pro series x s console profile preset", "Profile")),
        };
        var worldItems = new List<(string Group, SettingsControlRow Row)>();
        var controlsItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("PC Controls & Input", BuildIniSettingRow("PC controls mode (Native)", "SUSPECT_NATIVE_PC_CONTROLS — built-in keyboard/mouse handler.", pcControlsBox, "pc controls mnk keyboard mouse env", "PC Controls & Input")),
            ("PC Controls & Input", BuildIniSettingRow("Mouse & keyboard enabled (Native)", "SUSPECT_NATIVE_MNK — 1 enables, 0 disables.", mnkBox, "mnk keyboard mouse env", "PC Controls & Input")),
            ("PC Controls & Input", BuildIniSettingRow("Disable gamepads (Native)", "SUSPECT_NATIVE_NO_PADS — 1 ignores controllers.", noPadsBox, "pads controllers disable env", "PC Controls & Input")),
        };
        var gameItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Owned content", BuildIniSettingRow("DLC: Ultimate Edition", "Adds Ultimate Edition entitlement to SUSPECT_OWNED / SUSPECT_NATIVE_OWNED.", dlcUltimateBox, "dlc ultimate edition owned", "Owned content")),
            ("Owned content", BuildIniSettingRow("DLC: Vice City Pack", "Adds Vice City Pack entitlement to SUSPECT_OWNED / SUSPECT_NATIVE_OWNED.", dlcViceCityBox, "dlc vice city pack owned", "Owned content")),
        };
        var advancedItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Overrides", BuildIniSettingRow("MFG Unlocker (Native)", "SUSPECT_NATIVE_MFG_UNLOCKER — enable/disable MFG unlocker DLL.", mfgUnlockerBox, "mfg unlocker frame generation env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Frame gen backend (Native)", "SUSPECT_NATIVE_FG_BACKEND — streamline, fsr, xess, or mvfg.", fgBackendBox, "fg backend streamline fsr xess mvfg env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Script null guard (Native)", "SUSPECT_NATIVE_SCRIPT_NULL — answer calls on missing script objects.", scriptNullBox, "script null crash guard env", "Overrides")),
            ("Overrides", BuildIniSettingRow("DLC owned flag (Native)", "SUSPECT_NATIVE_DLC_OWNED — force DLC entitlement flag.", dlcOwnedEnvBox, "dlc owned flag env", "Overrides")),
            ("Overrides", BuildIniSettingRow("DLSS 5 Neural Rendering route (Native)", "SUSPECT_DLSS_NR_ROUTE — choose 'opennr' for RTX 20/30/40 (requires NVIDIA driver 610.88+) or 'driver' for RTX 50.", dlssNrRouteBox, "dlss 5 neural rendering opennr driver route env", "Overrides")),
        };

        var controls = new List<(IniSettingsSchema.SettingEntry Entry, ComboBox Box)>();
        foreach (var entry in merged)
        {
            var current = entry.IsCommented ? "default" : entry.CurrentValue;
            var box = BuildSettingsCombo(entry.Choices, current, entry.Description);
            controls.Add((entry, box));

            string tabId;
            string group;
            if (SuspectPlacements.TryGetValue(entry.Key, out var placement))
            {
                tabId = placement.TabId;
                group = placement.Group;
            }
            else if (entry.Section.Equals("untested", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "advanced";
                group = "Engine overrides";
            }
            else if (entry.Section.Equals("layer", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "advanced";
                group = "Performance & Cache";
            }
            else
            {
                tabId = "world";
                group = "Detail & World";
            }

            var row = BuildIniSettingRow(entry.Label, entry.Description, box, $"{entry.Key} {entry.Section}", group);
            switch (tabId)
            {
                case "display": displayItems.Add((group, row)); break;
                case "world": worldItems.Add((group, row)); break;
                case "game": gameItems.Add((group, row)); break;
                default: advancedItems.Add((group, row)); break;
            }
        }

        consoleProfileBox.SelectionChanged += (_, _) =>
        {
            if (SuspectPresetFor(SelectedComboTag(consoleProfileBox)) is not { } preset) return;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, _, v) in preset) map[k] = v;
            foreach (var (entry, box) in controls)
            {
                if (!map.TryGetValue(entry.Key, out var targetVal)) continue;
                var match = box.Items.OfType<ComboBoxItem>()
                    .FirstOrDefault(it => string.Equals(it.Tag as string, targetVal, StringComparison.OrdinalIgnoreCase));
                if (match != null) box.SelectedItem = match;
            }
        };

        var sections = new List<SettingsSectionTab>
        {
            new("display", "Display & Upscaling", "Resolution, frame-rate cap, upscaler, frame generation, latency, and HUD.", "\uE7F4", SortByGroupOrder(displayItems, SuspectDisplayGroupOrder)),
            new("world", "World & Effects", "Texture detail, draw distance, density, and post-processing effects.", "\uE706", SortByGroupOrder(worldItems, SuspectWorldGroupOrder)),
            new("controls", "Controls", "PC keyboard, mouse, and controller overrides for Suspect Native.", "\uE7FC", SortByGroupOrder(controlsItems, SuspectControlsGroupOrder)),
            new("game", "Game & DLC", "Language, first-person view, and owned DLC entitlements.", "\uE74C", SortByGroupOrder(gameItems, SuspectGameGroupOrder)),
            new("advanced", "Advanced", "CVV, pipeline cache, scaling, SUSPECT_NATIVE_* overrides, and all [untested] engine overrides.", "\uE90F", SortByGroupOrder(advancedItems, SuspectAdvancedGroupOrder)),
        };

        var note = $"Showing {merged.Count} settings.ini option(s) ({parsed.Count} from file) + DLC & SUSPECT_NATIVE_* env options. Resolution and CVV apply on next start. You can change other settings in-game by pressing F10.";

        Window? dialogRef = null;
        var win = ShowSidebarSettingsDialog(
            $"Suspect {edition} — Game Settings",
            path,
            note,
            sections,
            onSave: status =>
            {
                try
                {
                    var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var keySections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (entry, box) in controls)
                    {
                        var chosen = SelectedComboTag(box);
                        var initial = entry.IsCommented ? "default" : entry.CurrentValue;
                        if (!string.Equals(chosen, initial, StringComparison.OrdinalIgnoreCase))
                        {
                            updates[entry.Key] = chosen;
                            keySections[entry.Key] = string.IsNullOrWhiteSpace(entry.Section) ? "picture" : entry.Section;
                        }
                    }

                    // Apply and remember Suspect 3.3.0 console profile preset if chosen.
                    var chosenProfile = SelectedComboTag(consoleProfileBox);
                    if (SuspectPresetFor(chosenProfile) is { } preset)
                    {
                        foreach (var (k, sec, val) in preset)
                        {
                            updates[k] = val;
                            keySections[k] = sec;
                        }
                    }
                    _config.SuspectConsoleProfile = chosenProfile;
                    _configService.Save(_config);

                    if (updates.Count > 0)
                        IniSettingsSchema.WriteUpdates(path, updates, keySections);

                    var options = _launchStore.Get(RunnerIds.Suspect);
                    var env = new Dictionary<string, string>(options?.Env ?? new(), StringComparer.OrdinalIgnoreCase);
                    var ids = new List<string>();
                    if (dlcUltimateBox.IsChecked == true) ids.Add(SuspectUltimateId);
                    if (dlcViceCityBox.IsChecked == true) ids.Add(SuspectViceCityId);
                    if (ids.Count > 0)
                    {
                        var joined = string.Join(",", ids);
                        env["SUSPECT_OWNED"] = joined;
                        env["SUSPECT_NATIVE_OWNED"] = joined;
                    }
                    else
                    {
                        env.Remove("SUSPECT_OWNED");
                        env.Remove("SUSPECT_NATIVE_OWNED");
                    }

                    SetEnvOrRemove(env, "SUSPECT_NATIVE_PC_CONTROLS", SelectedComboTag(pcControlsBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_MNK", SelectedComboTag(mnkBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_NO_PADS", SelectedComboTag(noPadsBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_MFG_UNLOCKER", SelectedComboTag(mfgUnlockerBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_FG_BACKEND", SelectedComboTag(fgBackendBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_SCRIPT_NULL", SelectedComboTag(scriptNullBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_DLC_OWNED", SelectedComboTag(dlcOwnedEnvBox));
                    SetEnvOrRemove(env, "SUSPECT_DLSS_NR_ROUTE", SelectedComboTag(dlssNrRouteBox));

                    _launchStore.Set(RunnerIds.Suspect, new RunnerLaunchOptions { Env = env, ExtraArgs = options?.ExtraArgs ?? "" });
                    var launchErr = _launchStore.Save();

                    SuspectLog($"Saved Suspect {edition} game settings ({updates.Count} INI change(s) + env options).");
                    status.Text = launchErr == null
                        ? $"Saved {updates.Count} setting(s), DLC, and env options to {path}."
                        : $"Saved settings.ini, but env options could not be saved: {launchErr}";
                    status.Foreground = ThemeBrushes.Get(launchErr == null ? "Status.Success" : "Status.Attention");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    status.Text = "Could not save: " + ex.Message;
                    status.Foreground = ThemeBrushes.Get("Status.DangerMuted");
                }
            },
            onOpenFile: status =>
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        status.Text = "settings.ini does not exist yet. Start Suspect once first.";
                        return;
                    }
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                }
                catch (Exception ex) { status.Text = "Could not open file: " + ex.Message; }
            },
            extraLeftButton: ("Nvidia Shader Heap", async () =>
            {
                Opened("suspect:nvheap");
                if (_runnerRegistry.FindProfile(RunnerIds.Suspect) is not { } sp)
                    return "Suspect runner profile not found.";
                return await ApplyVodkaProfileAsync(dialogRef ?? this, sp);
            }));

        dialogRef = win;
        win.ShowDialog();
    }
}
