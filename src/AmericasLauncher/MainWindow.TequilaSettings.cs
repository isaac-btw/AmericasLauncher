// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern WingVIn-style left-sidebar Game Settings dialog for Tequila.
/// Includes every Tequila launcher start/DLC option plus all active &amp; native settings.ini options
/// grouped into clean sidebar sections with live search.
/// </summary>
public partial class MainWindow
{
    private sealed record TqIniSpec(string Section, string Key, string Label, string Description, string[] Choices);

    private static readonly string[] OnOff = ["default", "off", "on"];
    private static readonly string[] Pct100 = ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"];
    private static readonly string[] Pct0to100 = ["default", "0%", "10%", "20%", "30%", "40%", "50%", "60%", "70%", "80%", "90%", "100%"];
    private static readonly string[] NitsChoices = ["default", "400", "500", "600", "800", "1000", "1200", "1500", "2000", "2500", "3000", "4000"];

    private static readonly TqIniSpec[] TequilaDisplayHdrSpecs =
    [
        new("picture", "display_mode", "Window mode", "Borderless fills the monitor; Windowed uses a movable frame.", ["default", "borderless", "windowed"]),
        new("picture", "frame_rate", "Frame-rate cap", "Target frame-rate limit.", ["default", "20", "25", "30", "40", "60", "120"]),
        new("picture", "aspect_ratio", "Aspect ratio", "Presentation aspect ratio.", ["default", "auto", "16:9", "21:9", "32:9", "16:10", "4:3"]),
        new("picture", "scaling_mode", "Scaling mode", "Window scaling behavior.", ["default", "aspect", "fill", "integer"]),
        new("picture", "supersampling", "Supersampling", "Renders above output resolution for extra sharpness.", ["default", "off", "on"]),
        new("picture", "stretch", "Stretch", "Stretch picture to fill the window.", OnOff),
        new("picture", "pause_bars", "Black bars beside pause menu", "Shows or hides side bars in the pause menu.", OnOff),
        new("picture", "cutscene_bars", "Black bars in cutscenes", "Shows or hides cinematic bars in cutscenes.", OnOff),
        new("picture", "sync_interval", "Sync interval", "Swapchain present sync interval.", ["default", "0", "1", "2"]),
        new("picture", "hdr", "HDR10", "BT.2020 PQ output (requires Windows HDR enabled).", OnOff),
        new("picture", "hdr_peak_brightness", "HDR peak brightness", "Peak highlight brightness in nits.", NitsChoices),
        new("picture", "hdr_black_level", "HDR black level", "Shadow black level (0–100).", Pct0to100),
        new("picture", "hdr_brightness", "HDR brightness", "Overall HDR brightness (0–100).", Pct0to100),
        new("picture", "hdr_paper_white", "HDR paper white", "HUD/UI brightness in nits.", ["default", "80", "100", "120", "150", "180", "203", "250", "300", "400", "500"]),
        new("picture", "hdr_ui_nits", "RenoDX UI brightness", "UI brightness when RenoDX HDR is active.", ["default", "80", "100", "120", "150", "203", "250", "300", "400"]),
        new("picture", "hdr_brightness_multiplier", "HDR Brightness Multiplier", "Multiplier for HDR brightness (Native).", ["default", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0"]),
        new("picture", "hdr_peak_nits", "HDR Peak Nits (Native)", "Peak display nits override (Native).", NitsChoices),
        new("picture", "dolby_vision", "Windows Dolby Vision compatibility", "Enable Dolby Vision compatibility mode (Native).", OnOff),
        new("picture", "gamma", "Gamma", "Picture gamma adjustment.", ["default", "0.8", "0.9", "1.0", "1.1", "1.2"]),
        new("picture", "exposure", "Exposure (EV)", "Overall scene exposure adjustment (-2.0 to +2.0 EV).", ["default", "-2.0", "-1.5", "-1.0", "-0.75", "-0.5", "-0.25", "0.0", "+0.25", "+0.5", "+0.75", "+1.0", "+1.5", "+2.0"]),
    ];

    private static readonly TqIniSpec[] TequilaUpscalingSpecs =
    [
        new("picture", "upscaler", "Upscaler", "DLSS, FSR, XeSS, or game default (TAAU).", ["default", "off", "dlss", "fsr", "xess"]),
        new("picture", "upscaler_mode", "Upscaler mode", "Internal render resolution quality preset.", ["default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance"]),
        new("picture", "upscaler_sharpening", "Upscaler sharpening", "Sharpening strength (off to 1.0).", ["default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1"]),
        new("picture", "upscaler_sharpener", "DLSS sharpener", "RCAS, CAS, or NIS sharpening filter.", ["default", "rcas", "cas", "nis"]),
        new("picture", "dlss_preset", "DLSS model", "Transformer/CNN model preset (M, L, K, J).", ["default", "m", "l", "k", "j"]),
        new("picture", "fsr4_int8", "FSR 4 INT8 model", "Uses fsr4-int8/amd_fidelityfx_upscaler_dx12.dll (next launch).", OnOff),
        new("picture", "frame_generation", "Frame generation", "Generated frames multiplier.", ["default", "off", "2x", "3x", "4x"]),
        new("picture", "frame_generator", "Frame generator", "DLSS, FSR, or XeSS frame generation.", ["default", "dlss", "fsr", "xess"]),
        new("picture", "reflex", "NVIDIA Reflex", "Reduces system latency.", ["default", "off", "on", "boost"]),
        new("picture", "frame_warp", "Reflex 2 Frame Warp", "Warps the 3D view toward your aim.", OnOff),
        new("picture", "frame_warp_reach", "Frame Warp reach", "Maximum degrees Frame Warp may turn a frame.", ["default", "1.0", "1.5", "1.9", "2.5", "3.0", "4.0"]),
        new("picture", "taa", "TAA", "Temporal anti-aliasing toggle.", OnOff),
        new("picture", "pace", "Frame pacing", "Smooth frame pacing mode (Native).", OnOff),
    ];

    private static readonly TqIniSpec[] TequilaRayTracingSpecs =
    [
        new("picture", "ray_tracing", "Ray Tracing", "Hardware, software, or off (Native, next launch).", ["default", "hardware", "software", "off"]),
        new("picture", "path_tracing", "Path Tracing", "Lite adds contact shadows; Full adds sun shadows & bounce (Native, DXR 1.1).", ["default", "off", "lite", "full"]),
        new("picture", "standalone_rtao", "Standalone RTAO", "Ray-traced ambient occlusion when Path Tracing is off.", OnOff),
        new("picture", "ray_reconstruction", "Ray Reconstruction", "DLSS denoiser for ray-traced reflections and shadows.", OnOff),
        new("picture", "rr_preset", "Ray Reconstruction preset", "DLSS RR model preset.", ["default", "a", "b", "c", "d", "e", "f"]),
        new("picture", "beer_rr", "Max Ray Tracing", "Maximum ray-tracing detail with Ray Reconstruction.", OnOff),
        new("picture", "full_reflections", "Full-detail reflections", "Traces ray-traced reflections at full detail (next launch).", OnOff),
        new("picture", "hw_rt_host", "RT build (hardware)", "Hardware ray-tracing acceleration structure build.", OnOff),
        new("picture", "hw_rt_positions", "RT hit triangles (HW)", "Hardware RT hit triangle positions.", OnOff),
        new("picture", "hw_rt_compact", "RT compaction (HW)", "Hardware RT BLAS compaction.", OnOff),
        new("picture", "distant_rt_shadows", "Distant RT shadows", "Extends ray-traced shadows to distant geometry.", OnOff),
        new("picture", "neural_rendering", "Neural Rendering (DLSS 5)", "Enables DLSS 5 neural rendering pass.", OnOff),
        new("picture", "neural_rendering_scale", "Neural Rendering resolution", "Render scale for DLSS 5 neural rendering.", ["default", "100%", "75%", "50%", "25%"]),
        new("picture", "nr_intensity", "NR Intensity", "Strength of DLSS 5 neural rendering.", Pct0to100),
        new("picture", "nr_structure", "NR Local Structure", "Local structure enhancement.", Pct0to100),
        new("picture", "nr_tone", "NR Local Tone", "Local tone adjustment.", Pct0to100),
        new("picture", "nr_skin", "NR Skin Structure", "Skin detail preservation.", Pct0to100),
        new("picture", "nr_preset", "NR Preset", "Neural rendering preset.", ["default", "auto", "a", "b", "c"]),
        new("picture", "nr_style", "NR Style", "Visual style preset for neural rendering.", ["default", "natural", "standard", "cinematic"]),
        new("picture", "nr_passes", "NR Passes", "Number of sequential DLSS 5 passes (1–10).", ["default", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10"]),
        new("picture", "nr_color_tone", "NR Color Tone", "Color tone strength for neural rendering.", Pct0to100),
    ];

    private static readonly TqIniSpec[] TequilaPictureSpecs =
    [
        new("picture", "texture_detail", "Texture detail", "Streamed texture resolution.", ["default", "full", "1 level down", "2 levels down"]),
        new("picture", "sharper_textures", "Sharper Textures", "Loads textures based on screen resolution (uses more VRAM, Native).", OnOff),
        new("picture", "mip_bias", "Texture LOD bias", "Negative values look sharper; positive values blurrier.", ["default", "-2.0", "-1.5", "-1.0", "-0.5", "0.0", "0.5", "1.0"]),
        new("picture", "draw_scale", "Draw distance", "Scales object and grass detail distance.", Pct100),
        new("picture", "crowd_density", "Crowd density", "Ambient pedestrian density.", Pct100),
        new("picture", "traffic_density", "Traffic density", "Ambient vehicle density.", Pct100),
        new("picture", "depth_of_field", "Depth of field", "Off disables depth-of-field blur.", OnOff),
        new("picture", "first_person", "First-person view", "Character's view on foot and while driving.", OnOff),
        new("picture", "first_person_fov", "First-person FOV", "Base horizontal FOV at 16:9.", ["default", "70", "75", "80", "85", "90", "95", "100", "105", "110", "115", "120"]),
        new("picture", "motion_blur", "Motion blur", "Camera motion blur.", OnOff),
        new("picture", "motion_blur_limit", "Motion blur limit", "Upper limit on motion blur length.", ["default", "0.25", "0.5", "0.75", "1.0"]),
        new("picture", "motion_blur_scale", "Motion blur scale", "Scales motion blur intensity.", ["default", "0.0", "0.25", "0.5", "0.75", "1.0"]),
        new("picture", "vignette", "Vignette", "Darkened screen corners.", OnOff),
        new("picture", "aim_vignette", "Aim and speed vignette", "Dark vignette when aiming or moving fast.", OnOff),
        new("picture", "dark_edges", "Dark screen edges", "Top, bottom, and side darkening.", OnOff),
        new("picture", "heat_haze", "Heat haze", "Heat shimmer distortion.", OnOff),
        new("picture", "yellow_filter", "Yellow color filter", "Reduces yellow color cast.", Pct0to100),
        new("picture", "color_temperature", "Color temperature", "Cooler (-) or warmer (+) white balance.", ["default", "-50%", "-25%", "-10%", "0%", "+10%", "+25%", "+50%"]),
        new("picture", "darkening_strength", "Screen darkening strength", "Strength of screen-edge darkening.", Pct0to100),
        new("picture", "screen_overlay", "Screen overlay", "Post-process screen overlay.", OnOff),
        new("picture", "lens_flare", "Lens flare", "Camera lens flare effect.", OnOff),
        new("picture", "weather", "Weather override", "Forces a specific weather condition (Native).", ["default", "clear", "sunny", "cloudy", "overcast", "rain", "storm", "fog"]),
        new("picture", "shadow_lift", "Gray shadow lift", "Adjusts lifted gray shadows.", OnOff),
        new("picture", "water_light", "Water light", "Water lighting tweak.", OnOff),
        new("picture", "light_estimate", "Light estimate", "Ambient light estimation.", OnOff),
        new("picture", "neutral_probe", "Neutral probe light", "Uses neutral reflection probe lighting.", OnOff),
        new("picture", "reflection_estimate", "Reflection estimate", "Reflection intensity estimation.", OnOff),
        new("picture", "fog_cap", "Fog brightness cap", "Caps overly bright volumetric fog.", OnOff),
        new("picture", "mirror_light", "Mirror light", "Mirror reflection lighting.", OnOff),
        new("picture", "rain_fix", "Rain fix", "Fixes rain rendering artifacts.", OnOff),
    ];

    private static readonly TqIniSpec[] TequilaOverlayAudioSpecs =
    [
        new("picture", "f10_style", "F10 menu style", "Tequila Liquid Glass or Game monochrome style.", ["default", "tequila", "game"]),
        new("picture", "hud_placement", "HUD placement", "HUD margin/alignment mode.", ["default", "screen", "safe", "ultrawide"]),
        new("picture", "hud_scale", "HUD scale", "HUD size scaling.", ["default", "75%", "85%", "100%", "110%", "125%"]),
        new("picture", "panel_scale", "Overlay panel scale", "F9/F10 panel scale.", ["default", "75%", "90%", "100%", "115%", "125%", "150%"]),
        new("picture", "panel_opacity", "Overlay panel opacity", "F9/F10 panel background opacity.", ["default", "25%", "50%", "75%", "90%", "100%"]),
        new("picture", "panel_side", "F9 panel side", "Which side of the screen shows the F9 panel.", ["default", "left", "right"]),
        new("picture", "overlay_mode", "Performance overlay mode", "How the performance overlay is displayed.", ["default", "off", "compact", "full"]),
        new("picture", "overlay_key", "Performance overlay key", "Hotkey to toggle the F9 performance overlay.", ["default", "F9", "F8", "F11", "Home", "End"]),
        new("picture", "perf_alerts", "Performance alerts", "Shows low-FPS/VRAM warning alerts.", OnOff),
        new("picture", "first_person_key", "First-person key", "Hotkey to toggle first-person camera.", ["default", "V", "C", "F5"]),
        new("picture", "pad_first_person", "First-person shortcut (pad)", "Controller shortcut for first-person view.", ["default", "off", "on"]),
        new("picture", "camera_notice", "Camera switch notice", "Shows notification when changing view.", OnOff),
        new("picture", "first_person_prompt", "In-game 1P/3P prompt", "Shows on-screen camera toggle prompt.", OnOff),
        new("picture", "audio_volume", "Volume", "Master output volume.", Pct0to100),
        new("picture", "audio_mute_background", "Mute in background", "Mute audio when the game window is unfocused.", OnOff),
        new("picture", "audio_speakers", "Speakers", "Output channel layout.", ["default", "stereo", "5.1", "7.1"]),
        new("picture", "audio_latency", "Audio latency", "Audio buffer latency preset.", ["default", "low", "balanced", "high"]),
        new("picture", "audio_cores", "Audio cores", "CPU thread count for audio mixing.", ["default", "1", "2", "4"]),
        new("picture", "audio_realtime", "Real-time audio", "Prioritizes real-time audio mixing thread.", OnOff),
        new("picture", "dsp_gain", "World speaker volume", "In-world speaker DSP gain.", Pct0to100),
    ];

    private static readonly TqIniSpec[] TequilaSystemSpecs =
    [
        new("picture", "dark_title", "Dark title bar", "Uses a dark window title bar.", OnOff),
        new("picture", "skip_intro", "Skip intro videos", "Skips intro logo videos in Native mode.", OnOff),
        new("picture", "skip_start", "Skip start screen", "Skips the start screen prompt when possible.", OnOff),
        new("picture", "keep_awake", "Keep screen on", "Prevents display sleep while playing.", OnOff),
        new("picture", "pause_idle", "Idle power saver", "Reduces resource usage when paused/unfocused.", OnOff),
        new("picture", "record_side", "Render thread priority boost", "Boosts render thread priority for smoother pacing.", OnOff),
        new("picture", "preload_workers", "Precompile workers", "Number of shader precompile worker threads.", ["default", "1", "2", "4", "8", "12", "16"]),
        new("picture", "leave_out", "Heap defrag and heat haze", "Controls optional heap defrag/heat haze pass.", OnOff),
        new("picture", "nvapi_cvv", "NVAPI CPU-Visible VRAM (CVV)", "Uses NVAPI CPU-Visible VRAM optimization on RTX cards.", OnOff),
    ];

    private void TequilaGameSettings_Click(object sender, RoutedEventArgs e) => ShowTequilaGameSettings();

    private void TequilaRuntime_Click(object sender, RoutedEventArgs e) => ShowTequilaRuntimeDialog();

    private void ShowTequilaGameSettings()
    {
        try { TequilaService.PrepareFolder(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { TequilaLog("ERROR: " + ex.Message); }

        var state = TequilaService.LoadState();
        var path = TequilaSettings.SettingsPath;
        var parsedIni = IniSettingsSchema.ParseFile(path);
        var currentByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in parsedIni)
            if (!e.IsCommented) currentByKey[e.Key] = e.CurrentValue;

        // Start & DLC tab (TequilaService state)
        var consoleBox = BuildSettingsCombo(["series-s", "series-x"], state.SeriesS ? "series-s" : "series-x", "Target console profile.");
        var resBox = BuildSettingsCombo(TequilaSettings.Resolutions, state.Resolution, "Output resolution on launch.");

        CheckBox StateCheck(bool value) => new() { Content = "Enabled", IsChecked = value, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var native = StateCheck(state.Native);
        var skipIntro = StateCheck(state.SkipIntro);
        var vsync = StateCheck(state.Vsync);
        var overlay = StateCheck(state.PerfOverlay);
        var trophies = StateCheck(state.Trophies);
        var weatherFix = StateCheck(state.WeatherFix);
        var ultimate = StateCheck(state.UltimateEdition);
        var viceCity = StateCheck(state.ViceCityPack);

        var startRows = new List<SettingsControlRow>
        {
            BuildIniSettingRow("Console", "Xbox Series S or Series X profile.", consoleBox, "console series"),
            BuildIniSettingRow("Resolution", "Output resolution passed when starting Tequila.", resBox, "resolution"),
            BuildIniSettingRow("Experimental: Native PC renderer", "Builds a Windows executable from your copy (~7.5 GB, can take 30+ min first time).", native, "native pc renderer"),
            BuildIniSettingRow("Skip intro", "Skips startup intro videos.", skipIntro, "skip intro"),
            BuildIniSettingRow("VSync", "Enables vertical synchronization.", vsync, "vsync"),
            BuildIniSettingRow("Performance overlay", "Shows performance stats overlay on launch.", overlay, "performance overlay"),
            BuildIniSettingRow("Trophies", "Enables local trophies & unlock notifications.", trophies, "trophies achievements"),
            BuildIniSettingRow("Dynamic weather fix", "Applies dynamic weather stability fix.", weatherFix, "dynamic weather fix"),
            BuildIniSettingRow("DLC: Ultimate Edition", "Adds Ultimate Edition entitlement to LARP_OWNED.", ultimate, "dlc ultimate edition"),
            BuildIniSettingRow("DLC: Vice City Pack", "Adds Vice City Pack entitlement to LARP_OWNED.", viceCity, "dlc vice city pack"),
        };

        var knownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var iniControls = new List<(string Section, string Key, string Initial, ComboBox Box)>();

        List<SettingsControlRow> BuildSpecs(TqIniSpec[] specs)
        {
            var rows = new List<SettingsControlRow>();
            foreach (var s in specs)
            {
                knownKeys.Add(s.Key);
                var current = currentByKey.GetValueOrDefault(s.Key, "default");
                var box = BuildSettingsCombo(s.Choices, current, s.Description);
                iniControls.Add((s.Section, s.Key, current, box));
                rows.Add(BuildIniSettingRow(s.Label, s.Description, box, $"{s.Key} {s.Section}"));
            }
            return rows;
        }

        var displayRows = BuildSpecs(TequilaDisplayHdrSpecs);
        var upscalingRows = BuildSpecs(TequilaUpscalingSpecs);
        var rtRows = BuildSpecs(TequilaRayTracingSpecs);
        var pictureRows = BuildSpecs(TequilaPictureSpecs);
        var overlayAudioRows = BuildSpecs(TequilaOverlayAudioSpecs);
        var systemRows = BuildSpecs(TequilaSystemSpecs);

        // Include any additional keys found in the user's actual settings.ini so nothing is ever hidden.
        foreach (var extra in parsedIni.Where(e => !knownKeys.Contains(e.Key)))
        {
            var current = extra.IsCommented ? "default" : extra.CurrentValue;
            var box = BuildSettingsCombo(extra.Choices, current, extra.Description);
            iniControls.Add((string.IsNullOrWhiteSpace(extra.Section) ? "picture" : extra.Section, extra.Key, current, box));
            systemRows.Add(BuildIniSettingRow(extra.Label, extra.Description, box, $"{extra.Key} {extra.Section}"));
        }

        var sections = new List<SettingsSectionTab>
        {
            new("start", "Start & DLC", "Console profile, resolution, Native PC renderer, launch toggles, and DLC options.", "\uE7FC", startRows),
            new("display", "Display & HDR", "Window mode, frame-rate cap, aspect ratio, scaling, HDR10, Dolby Vision, gamma, and exposure.", "\uE7F4", displayRows),
            new("upscaling", "Upscaling & Frame Gen", "DLSS, FSR 4, XeSS, sharpening, frame generation, NVIDIA Reflex, and Frame Warp.", "\uE945", upscalingRows),
            new("rt", "Ray Tracing & DLSS 5", "Hardware/software RT, Path Tracing, RTAO, Ray Reconstruction, and DLSS 5 Neural Rendering.", "\uE706", rtRows),
            new("picture", "Picture & Effects", "Textures, LOD bias, draw distances, densities, first-person view, camera effects, and lighting.", "\uEB9F", pictureRows),
            new("audio", "Overlay, HUD & Audio", "F10/F9 menu styling, HUD scaling, hotkeys, and audio settings.", "\uE767", overlayAudioRows),
            new("system", "System & Advanced", "Window/system tweaks, shader precompile workers, NVAPI CVV, and extra settings.ini keys.", "\uE90F", systemRows),
        };

        var totalIni = iniControls.Count;
        var win = ShowSidebarSettingsDialog(
            "Tequila — Game Settings",
            path,
            $"Showing {startRows.Count} launch/DLC options + {totalIni} settings.ini options. You can change other settings in-game by pressing F10.",
            sections,
            onSave: status =>
            {
                try
                {
                    VerifyTequilaProfilePaths();
                    ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, path);
                    var next = TequilaService.LoadState();
                    next.SeriesS = SelectedComboTag(consoleBox) == "series-s";
                    next.Resolution = SelectedComboTag(resBox);
                    next.Native = native.IsChecked == true;
                    next.SkipIntro = skipIntro.IsChecked == true;
                    next.Vsync = vsync.IsChecked == true;
                    next.PerfOverlay = overlay.IsChecked == true;
                    next.Trophies = trophies.IsChecked == true;
                    next.WeatherFix = weatherFix.IsChecked == true;
                    next.UltimateEdition = ultimate.IsChecked == true;
                    next.ViceCityPack = viceCity.IsChecked == true;
                    TequilaService.SaveState(next);

                    var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var keySections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (sec, key, initial, box) in iniControls)
                    {
                        var chosen = SelectedComboTag(box);
                        if (!string.Equals(chosen, initial, StringComparison.OrdinalIgnoreCase))
                        {
                            updates[key] = chosen;
                            keySections[key] = sec;
                        }
                    }
                    if (updates.Count > 0)
                        IniSettingsSchema.WriteUpdates(path, updates, keySections);

                    status.Text = $"Saved launch options and {updates.Count} settings.ini change(s). Changes apply on next start.";
                    status.Foreground = ThemeBrushes.Get("Status.Success");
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
                        status.Text = "settings.ini does not exist yet. Start Tequila once or click Save to create it.";
                        return;
                    }
                    ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, path);
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                }
                catch (Exception ex) { status.Text = "Could not open file: " + ex.Message; }
            },
            extraLeftButton: ("Nvidia Shader Heap", SetTequilaShaderHeapAsync));

        win.ShowDialog();
    }

    /// <summary>Runs tequila.exe's own nvprofile command, asking Windows for administrator rights when needed.</summary>
    private async Task<string> SetTequilaShaderHeapAsync()
    {
        if (!TequilaService.IsInstalled) return "Install Tequila first.";
        if (_tqRunning) return "Close the game before changing the NVIDIA shader heap.";
        try
        {
            var code = await ProcessRunner.RunAsync(TequilaService.EngineExe, "nvprofile",
                TequilaService.Dir, line => TequilaLog(line), CancellationToken.None);
            if (code == 0) return "NVIDIA shader heap updated.";
            var start = new ProcessStartInfo(TequilaService.EngineExe, "nvprofile")
            {
                WorkingDirectory = TequilaService.Dir,
                UseShellExecute = true,
                Verb = "runas",
            };
            using var proc = Process.Start(start);
            if (proc == null) return "Could not start tequila.exe.";
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0 ? "NVIDIA shader heap updated." : $"nvprofile exited with code {proc.ExitCode}.";
        }
        catch (Exception ex)
        {
            return "Could not set NVIDIA shader heap: " + ex.Message;
        }
    }
}
