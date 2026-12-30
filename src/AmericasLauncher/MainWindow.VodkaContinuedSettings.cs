// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern WingVIn-style left-sidebar Game Settings dialog for Vodka Continued.
/// Mirrors Vodka Continued's own launcher sidebar (Graphics, Display, Controls, Game, Advanced),
/// persists launcher-level options directly to _launchStore (LARP_* env vars and --stream-budget / --card-budget flags),
/// and includes every setting from data\7952987A\settings.ini ([picture], [controller], and all 81 [untested] overrides).
/// </summary>
public partial class MainWindow
{
    private const string VcUltimateId = "9PN4LLBR8RCH";
    private const string VcViceCityId = "9PLVSSH8849X";

    private sealed record VcKeyPlacement(string TabId, string Group);

    // Maps every key from Vodka Continued's launcher/src/pages/settings/sections.ts to its exact tab and group.
    private static readonly Dictionary<string, VcKeyPlacement> VcLauncherPlacements = new(StringComparer.OrdinalIgnoreCase)
    {
        // Graphics — Preset
        ["preset"] = new("graphics", "Preset"),
        ["console"] = new("graphics", "Preset"),

        // Graphics — Image quality
        ["upscaler"] = new("graphics", "Image quality"),
        ["upscaler_mode"] = new("graphics", "Image quality"),
        ["upscaler_sharpener"] = new("graphics", "Image quality"),
        ["upscaler_sharpening"] = new("graphics", "Image quality"),
        ["ray_reconstruction"] = new("graphics", "Image quality"),
        ["raw_reflections"] = new("graphics", "Image quality"),
        ["rr_preset"] = new("graphics", "Image quality"),
        ["dlss_preset"] = new("graphics", "Image quality"),

        // Graphics — Frame generation
        ["frame_generation"] = new("graphics", "Frame generation"),
        ["frame_generator"] = new("graphics", "Frame generation"),
        ["use_mfg_unlocker"] = new("graphics", "Frame generation"),

        // Graphics — Input delay
        ["reflex"] = new("graphics", "Input delay"),
        ["anti_lag"] = new("graphics", "Input delay"),
        ["frame_warp"] = new("graphics", "Input delay"),

        // Graphics — Detail
        ["texture_detail"] = new("graphics", "Detail"),
        ["texture_sharpness"] = new("graphics", "Detail"),
        ["anisotropic_filtering"] = new("graphics", "Detail"),
        ["full_reflections"] = new("graphics", "Detail"),
        ["shadow_smoothing"] = new("graphics", "Detail"),
        ["draw_scale"] = new("graphics", "Detail"),
        ["crowd_density"] = new("graphics", "Detail"),
        ["traffic_density"] = new("graphics", "Detail"),

        // Graphics — Effects
        ["motion_blur"] = new("graphics", "Effects"),
        ["depth_of_field"] = new("graphics", "Effects"),
        ["color_filter"] = new("graphics", "Effects"),
        ["vignette"] = new("graphics", "Effects"),
        ["aim_vignette"] = new("graphics", "Effects"),
        ["dark_edges"] = new("graphics", "Effects"),
        ["heat_haze"] = new("graphics", "Effects"),

        // Graphics — Experimental (Neural Rendering)
        ["neural_rendering"] = new("graphics", "Experimental"),
        ["neural_rendering_scale"] = new("graphics", "Experimental"),
        ["neural_rendering_passes"] = new("graphics", "Experimental"),
        ["neural_rendering_style"] = new("graphics", "Experimental"),
        ["neural_rendering_strength"] = new("graphics", "Experimental"),
        ["neural_rendering_detail"] = new("graphics", "Experimental"),
        ["neural_rendering_local_tone"] = new("graphics", "Experimental"),
        ["neural_rendering_skin_detail"] = new("graphics", "Experimental"),
        ["neural_rendering_auto_mask"] = new("graphics", "Experimental"),
        ["neural_rendering_preset"] = new("graphics", "Experimental"),

        // Display — Screen
        ["display_mode"] = new("display", "Screen"),
        ["game_display"] = new("display", "Screen"),
        ["aspect_ratio"] = new("display", "Screen"),
        ["ultrawide"] = new("display", "Screen"),
        ["no_letterbox"] = new("display", "Screen"),
        ["vsync"] = new("display", "Screen"),
        ["live_vsync"] = new("display", "Screen"),
        ["frame_rate"] = new("display", "Screen"),
        ["frame_pacing"] = new("display", "Screen"),

        // Display — Brightness and HDR
        ["gamma"] = new("display", "Brightness and HDR"),
        ["hdr"] = new("display", "Brightness and HDR"),
        ["hdr_peak_brightness"] = new("display", "Brightness and HDR"),
        ["hdr_paper_white"] = new("display", "Brightness and HDR"),
        ["hdr_black_level"] = new("display", "Brightness and HDR"),
        ["hdr_brightness"] = new("display", "Brightness and HDR"),

        // Display — Overlays
        ["perf_overlay"] = new("display", "Overlays"),
        ["panel_scale"] = new("display", "Overlays"),
        ["panel_side"] = new("display", "Overlays"),
        ["panel_position"] = new("display", "Overlays"),
        ["overlay_opacity"] = new("display", "Overlays"),
        ["panel_key"] = new("display", "Overlays"),
        ["perf_alerts"] = new("display", "Overlays"),
        ["menu_key"] = new("display", "Overlays"),
        ["menu_scale"] = new("display", "Overlays"),
        ["first_person_key"] = new("display", "Overlays"),

        // Controls — General
        ["enabled"] = new("controls", "General"),

        // Controls — Mouse
        ["sensitivity"] = new("controls", "Mouse"),
        ["aim_sensitivity"] = new("controls", "Mouse"),
        ["invert_y"] = new("controls", "Mouse"),
        ["menu_mouse"] = new("controls", "Mouse"),
        ["wheel_weapon_switch"] = new("controls", "Mouse"),

        // Controls — Keyboard
        ["prompts"] = new("controls", "Keyboard"),
        ["native_actions"] = new("controls", "Keyboard"),
        ["aircraft_bumper_yaw"] = new("controls", "Keyboard"),
        ["aircraft_tenkeyless"] = new("controls", "Keyboard"),
        ["auto_pad_layout"] = new("controls", "Keyboard"),
        ["keyboard_driving"] = new("controls", "Keyboard"),
        ["vehicle_auto_center"] = new("controls", "Keyboard"),
        ["gas_rise_ms"] = new("controls", "Keyboard"),
        ["sprint_mode"] = new("controls", "Keyboard"),

        // Controls — DualSense
        ["controller_connection"] = new("controls", "DualSense"),
        ["controller_vibration_strength"] = new("controls", "DualSense"),
        ["controller_haptics_boost"] = new("controls", "DualSense"),
        ["controller_trigger_strength"] = new("controls", "DualSense"),
        ["controller_trigger_aim"] = new("controls", "DualSense"),
        ["controller_trigger_shoot"] = new("controls", "DualSense"),
        ["controller_trigger_brake"] = new("controls", "DualSense"),
        ["controller_trigger_gas"] = new("controls", "DualSense"),
        ["controller_trigger_stiffness"] = new("controls", "DualSense"),

        // Controls — Sound and light
        ["controller_speaker"] = new("controls", "Sound and light"),
        ["controller_speaker_volume"] = new("controls", "Sound and light"),
        ["controller_mute_button"] = new("controls", "Sound and light"),
        ["controller_speaker_phone"] = new("controls", "Sound and light"),
        ["controller_cop_scanner"] = new("controls", "Sound and light"),
        ["controller_light_bar"] = new("controls", "Sound and light"),
        ["controller_light_bar_color"] = new("controls", "Sound and light"),
        ["controller_light_bar_jason"] = new("controls", "Sound and light"),
        ["controller_light_bar_lucia"] = new("controls", "Sound and light"),
        ["controller_wanted_stars"] = new("controls", "Sound and light"),

        // Controls — Touchpad
        ["controller_touchpad"] = new("controls", "Touchpad"),
        ["controller_touchpad_sensitivity"] = new("controls", "Touchpad"),
        ["controller_touchpad_invert"] = new("controls", "Touchpad"),
        ["controller_swipe_up"] = new("controls", "Touchpad"),
        ["controller_swipe_up_hold"] = new("controls", "Touchpad"),
        ["controller_swipe_down"] = new("controls", "Touchpad"),
        ["controller_swipe_down_hold"] = new("controls", "Touchpad"),
        ["controller_swipe_left"] = new("controls", "Touchpad"),
        ["controller_swipe_left_hold"] = new("controls", "Touchpad"),
        ["controller_swipe_right"] = new("controls", "Touchpad"),
        ["controller_swipe_right_hold"] = new("controls", "Touchpad"),

        // Controls — Controller
        ["left_stick_sensitivity"] = new("controls", "Controller"),
        ["left_stick_curve"] = new("controls", "Controller"),
        ["right_stick_sensitivity"] = new("controls", "Controller"),
        ["right_stick_curve"] = new("controls", "Controller"),

        // Game — General
        ["game_language"] = new("game", "General"),
        ["quit_game"] = new("game", "General"),

        // Game — Camera
        ["first_person"] = new("game", "Camera"),
        ["first_person_fov"] = new("game", "Camera"),

        // Game — Fixes
        ["rain_fix"] = new("game", "Fixes"),
        ["weather_fix"] = new("game", "Fixes"),
        ["steadier_sound"] = new("game", "Fixes"),

        // Advanced — Rendering
        ["frame_warp_reach"] = new("advanced", "Rendering"),
        ["scaling_mode"] = new("advanced", "Rendering"),
        ["taa"] = new("advanced", "Rendering"),
        ["motion_blur_scale"] = new("advanced", "Rendering"),
        ["motion_blur_limit"] = new("advanced", "Rendering"),

        // Advanced — Presentation
        ["sync_interval"] = new("advanced", "Presentation"),
    };

    private static readonly string[] VcGraphicsGroupOrder =
        ["Preset", "Image quality", "Frame generation", "Input delay", "Detail", "Effects", "Experimental"];

    private static readonly string[] VcDisplayGroupOrder =
        ["Screen", "Brightness and HDR", "Overlays"];

    private static readonly string[] VcControlsGroupOrder =
        ["General", "Mouse", "Keyboard", "DualSense", "Sound and light", "Touchpad", "Controller", "Other"];

    private static readonly string[] VcGameGroupOrder =
        ["General", "Camera", "Fixes", "Owned content"];

    private static readonly string[] VcAdvancedGroupOrder =
        ["Rendering", "Performance", "Memory", "Presentation", "Overrides", "Engine overrides"];

    private static readonly string[] VcQualityChoices = ["default", "low", "medium", "high", "ultra"];
    private static readonly string[] VcSwitchChoices = ["default", "off", "on"];
    private static readonly string[] VcLodChoices = ["default", "0.25", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0"];

    // Keys managed directly via _launchStore (Env / ExtraArgs) so they aren't duplicated as INI entries.
    private static readonly HashSet<string> VcLaunchManagedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "dlss_preset", "rr_preset", "rain_fix",
    };

    // Built-in catalog covering ALL settings.ini options from Vodka Continued's engine
    // (picture, controller, and all 81 [untested] overrides). Parsed file values always take precedence.
    private static readonly IniSettingsSchema.SettingEntry[] VcBuiltinEntries =
    [
        // Graphics — Preset
        new("picture", "preset", "Quality preset", "Sets upscaling, frame generation, texture quality, draw distance, and crowd/traffic density.", ["default", "low", "medium", "high", "ultra"], "default", true),

        // Graphics — Image quality
        new("picture", "upscaler", "Upscaling", "Select DLSS, FSR, XeSS, TAAU, or off.", ["default", "off", "dlss", "fsr", "xess"], "default", true),
        new("picture", "upscaler_mode", "Upscaling mode", "Render resolution preset.", ["default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance"], "default", true),
        new("picture", "upscaler_sharpener", "Sharpening filter", "RCAS, CAS (DLSS only), or NIS.", ["default", "rcas", "cas", "nis"], "default", true),
        new("picture", "upscaler_sharpening", "Upscaler sharpening", "Sharpening strength (off to 1.0).", ["default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1"], "default", true),
        new("picture", "ray_reconstruction", "Ray Reconstruction", "DLSS denoiser for ray-traced reflections and shadows.", VcSwitchChoices, "default", true),
        new("picture", "raw_reflections", "Raw reflections", "Sharper, fuller reflections (needs DLSS + Ray Reconstruction).", VcSwitchChoices, "default", true),

        // Graphics — Frame generation
        new("picture", "frame_generation", "Frame generation", "Generated frames multiplier.", ["default", "off", "2x", "3x", "4x"], "default", true),
        new("picture", "frame_generator", "Frame generation type", "DLSS, FSR, or XeSS frame generation.", ["default", "dlss", "fsr", "xess"], "default", true),

        // Graphics — Input delay
        new("picture", "reflex", "NVIDIA Reflex", "Low latency mode.", ["default", "off", "on", "boost"], "default", true),
        new("picture", "anti_lag", "AMD Anti-Lag 2", "Low latency mode for AMD Radeon GPUs.", VcSwitchChoices, "default", true),
        new("picture", "frame_warp", "Reflex Frame Warp", "Warps the 3D view to latest mouse aim.", VcSwitchChoices, "default", true),

        // Graphics — Detail
        new("picture", "texture_detail", "Texture quality", "Streamed texture resolution.", ["default", "full", "1 level down", "2 levels down"], "default", true),
        new("picture", "texture_sharpness", "Texture sharpness", "LOD sharpness when upscaling.", ["default", "off", "soft", "sharp"], "default", true),
        new("picture", "anisotropic_filtering", "16x anisotropic filtering", "Keeps roads, floors and walls sharp at shallow angles.", VcSwitchChoices, "default", true),
        new("picture", "full_reflections", "Full-detail reflections", "Higher-detail water and glass reflections.", VcSwitchChoices, "default", true),
        new("picture", "shadow_smoothing", "Smooth lamp shadows", "Softens grainy ray-traced lamp shadows.", VcSwitchChoices, "default", true),
        new("picture", "draw_scale", "Draw distance", "Scales object and grass detail distance.", ["default", "20%", "30%", "40%", "50%", "60%", "70%", "80%", "90%", "100%", "125%", "150%"], "default", true),
        new("picture", "crowd_density", "Pedestrian density", "Ambient pedestrian spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),
        new("picture", "traffic_density", "Traffic density", "Ambient vehicle spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),

        // Graphics — Effects
        new("picture", "motion_blur", "Motion blur", "Camera motion blur.", VcSwitchChoices, "default", true),
        new("picture", "depth_of_field", "Depth of field", "Depth-of-field blur.", VcSwitchChoices, "default", true),
        new("picture", "color_filter", "Color filter", "Game color grading filter strength.", ["default", "off", "25%", "50%", "75%", "100%"], "default", true),
        new("picture", "vignette", "Vignette", "Darkened screen corners.", VcSwitchChoices, "default", true),
        new("picture", "aim_vignette", "Aim vignette", "Dark vignette when aiming or speeding.", VcSwitchChoices, "default", true),
        new("picture", "dark_edges", "Dark screen edges", "Top, bottom, and side darkening.", VcSwitchChoices, "default", true),
        new("picture", "heat_haze", "Heat haze", "Heat shimmer distortion.", VcSwitchChoices, "default", true),

        // Graphics — Experimental (Neural Rendering)
        new("picture", "neural_rendering", "Neural Rendering (DLSS 5)", "DLSS 5 neural rendering pass.", VcSwitchChoices, "default", true),
        new("picture", "neural_rendering_scale", "Neural rendering scale", "Internal resolution scale for neural rendering.", ["default", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "neural_rendering_passes", "Neural rendering passes", "Number of neural rendering passes.", ["default", "1", "2", "3", "4"], "default", true),
        new("picture", "neural_rendering_style", "Neural rendering style", "Look preset for neural rendering.", ["default", "natural", "cinematic", "sharp"], "default", true),
        new("picture", "neural_rendering_strength", "Neural rendering strength", "Blend strength of neural rendering.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "neural_rendering_detail", "Neural rendering detail", "Fine surface detail enhancement.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "neural_rendering_local_tone", "Neural rendering local tone", "Local contrast / tone adjustment.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "neural_rendering_skin_detail", "Neural rendering skin detail", "Character skin texture enhancement.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "neural_rendering_auto_mask", "Neural rendering auto mask", "Automatic masking for UI/sky/effects.", VcSwitchChoices, "default", true),
        new("picture", "neural_rendering_preset", "Neural rendering preset", "Overall neural rendering profile.", ["default", "off", "balanced", "quality"], "default", true),

        // Display — Screen
        new("picture", "display_mode", "Window mode", "Borderless fills the monitor; Windowed uses a movable frame.", ["default", "borderless", "windowed"], "default", true),
        new("picture", "frame_rate", "Frame rate limit", "Target frame-rate limit.", ["default", "20", "25", "30", "40", "60", "120"], "default", true),
        new("picture", "frame_pacing", "Smooth frame pacing", "Keeps frames evenly spaced below the cap.", VcSwitchChoices, "default", true),

        // Display — Brightness and HDR
        new("picture", "gamma", "Gamma", "Adjusts mid-tone brightness in SDR.", ["default", "1.8", "2.0", "2.2", "2.4", "2.6"], "default", true),
        new("picture", "hdr", "HDR", "Turn on HDR in Windows display settings first.", VcSwitchChoices, "default", true),
        new("picture", "hdr_peak_brightness", "HDR peak brightness", "Maximum display brightness in nits.", ["default", "400", "600", "800", "1000", "1500", "2000", "4000"], "default", true),
        new("picture", "hdr_paper_white", "HDR HUD brightness", "Brightness of HUD, menus and subtitles (nits).", ["default", "100", "150", "200", "250", "300", "400"], "default", true),
        new("picture", "hdr_black_level", "HDR black level", "Black floor adjustment.", ["default", "0", "0.01", "0.05", "0.1"], "default", true),
        new("picture", "hdr_brightness", "HDR picture brightness", "Overall picture brightness in HDR.", ["default", "0.8", "1.0", "1.2", "1.5"], "default", true),

        // Display — Overlays
        new("picture", "perf_overlay", "Performance overlay", "Shows FPS and frame-time HUD.", ["default", "off", "fps", "full"], "default", true),
        new("picture", "panel_scale", "Performance overlay size", "Scale factor for the performance overlay.", ["default", "75%", "100%", "125%", "150%", "200%"], "default", true),
        new("picture", "panel_position", "Performance overlay position", "Corner/side for the performance overlay.", ["default", "top-left", "top-right", "bottom-left", "bottom-right"], "default", true),
        new("picture", "overlay_opacity", "Overlay opacity", "Background opacity for overlays and notices.", ["default", "25%", "50%", "75%", "100%"], "default", true),
        new("picture", "perf_alerts", "Performance alerts", "When the performance advisor shows alerts or limiter bar.", ["default", "off", "auto", "always"], "default", true),
        new("picture", "menu_key", "Settings menu key", "In-game menu toggle key.", ["default", "F10", "F9", "F11", "F12", "Insert"], "default", true),
        new("picture", "first_person_key", "First-person key", "Key to toggle first-person camera.", ["default", "V", "F6", "F7", "F8"], "default", true),
        new("picture", "panel_key", "Performance overlay key", "Key to toggle performance overlay.", ["default", "F9", "F11", "F12"], "default", true),

        // Game — Camera
        new("picture", "first_person", "First-person view", "Character's view on foot and while driving.", VcSwitchChoices, "default", true),
        new("picture", "first_person_fov", "First-person FOV", "Field of view in first-person mode.", ["default", "70", "75", "80", "85", "90", "95", "100", "105", "110", "120"], "default", true),

        // Advanced — Rendering
        new("picture", "frame_warp_reach", "Frame Warp reach", "Maximum prediction reach for Reflex 2 Frame Warp.", ["default", "low", "medium", "high"], "default", true),
        new("picture", "scaling_mode", "Scaling mode", "Display/render scaling method.", ["default", "bilinear", "bicubic", "nearest"], "default", true),
        new("picture", "taa", "TAA", "Temporal anti-aliasing.", VcSwitchChoices, "default", true),
        new("picture", "motion_blur_scale", "Motion blur scale", "Intensity multiplier for motion blur.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "motion_blur_limit", "Motion blur limit", "Maximum blur sample distance.", ["default", "low", "medium", "high"], "default", true),

        // Advanced — Presentation
        new("picture", "sync_interval", "Sync interval", "With VSync on, 2 shows a frame every second refresh.", ["default", "0", "1", "2"], "default", true),

        // Controls — General
        new("controller", "enabled", "Keyboard & mouse controls", "Enables Vodka Continued's PC keyboard and mouse input.", VcSwitchChoices, "default", true),

        // Controls — Mouse
        new("controller", "sensitivity", "Weapon wheel sensitivity", "Camera speed in menus and the weapon wheel, and when raw mouse aim is off.", ["default", "0.25", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0", "2.5", "3.0"], "default", true),
        new("controller", "aim_sensitivity", "Aim sensitivity", "Mouse sensitivity while aiming.", ["default", "0.25", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0", "2.5", "3.0"], "default", true),
        new("controller", "invert_y", "Invert Y axis", "Inverts vertical mouse look.", VcSwitchChoices, "default", true),
        new("controller", "menu_mouse", "Mouse cursor in menus", "Click menus and drag the map with the mouse.", VcSwitchChoices, "default", true),
        new("controller", "wheel_weapon_switch", "Scroll wheel weapon switch", "Use the mouse wheel to switch weapons.", VcSwitchChoices, "default", true),

        // Controls — Keyboard
        new("controller", "prompts", "Button icons", "Which button icons the game shows.", ["default", "auto", "keys", "xbox", "playstation"], "default", true),
        new("controller", "native_actions", "Extra PC keys", "Enables extra keyboard shortcuts.", VcSwitchChoices, "default", true),
        new("controller", "aircraft_bumper_yaw", "Aircraft bumper yaw", "Puts aircraft yaw on L1/R1 (Q/E).", VcSwitchChoices, "default", true),
        new("controller", "aircraft_tenkeyless", "Tenkeyless aircraft keys", "Alternate flight keys for keyboards without a numpad.", VcSwitchChoices, "default", true),
        new("controller", "auto_pad_layout", "Match controller layout", "Matches keyboard keys to your in-game controller layout.", VcSwitchChoices, "default", true),
        new("controller", "keyboard_driving", "Keyboard driving", "Keyboard steering and throttle tuning.", VcSwitchChoices, "default", true),
        new("controller", "vehicle_auto_center", "Vehicle camera auto-center", "Recenter delay for the driving camera.", ["default", "auto", "off", "on"], "default", true),
        new("controller", "gas_rise_ms", "Keyboard gas ramp (ms)", "0 keeps full throttle immediately when W is pressed.", ["default", "0", "300", "500", "700", "1000", "1500"], "default", true),
        new("controller", "sprint_mode", "Sprint mode", "Choose how sprint is activated.", ["default", "tap", "holda", "click", "hold"], "default", true),

        // Controls — DualSense
        new("controller", "controller_connection", "Controller connection", "Preferred DualSense connection mode.", ["default", "auto", "usb", "bluetooth"], "default", true),
        new("controller", "controller_vibration_strength", "Vibration strength", "Overall controller rumble strength.", ["default", "0", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("controller", "controller_haptics_boost", "Haptics boost", "Boosts DualSense haptic feedback intensity.", VcSwitchChoices, "default", true),
        new("controller", "controller_trigger_strength", "Adaptive trigger strength", "Strength of DualSense adaptive triggers.", ["default", "0", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("controller", "controller_trigger_aim", "Aim trigger effect", "Adaptive trigger effect when aiming.", VcSwitchChoices, "default", true),
        new("controller", "controller_trigger_shoot", "Shoot trigger effect", "Adaptive trigger kick when firing.", VcSwitchChoices, "default", true),
        new("controller", "controller_trigger_brake", "Brake trigger effect", "Adaptive trigger resistance when braking.", VcSwitchChoices, "default", true),
        new("controller", "controller_trigger_gas", "Gas trigger effect", "Adaptive trigger resistance when accelerating.", VcSwitchChoices, "default", true),
        new("controller", "controller_trigger_stiffness", "Trigger stiffness", "Overall stiffness multiplier for adaptive triggers.", ["default", "0.25", "0.5", "0.75", "1.0", "1.25", "1.5"], "default", true),

        // Controls — Sound and light
        new("controller", "controller_speaker", "Controller speaker", "Plays supported game audio through the DualSense speaker.", VcSwitchChoices, "default", true),
        new("controller", "controller_speaker_volume", "Speaker volume", "DualSense speaker volume.", ["default", "0", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("controller", "controller_mute_button", "Mute button action", "Behavior of the DualSense mute button.", VcSwitchChoices, "default", true),
        new("controller", "controller_speaker_phone", "Phone audio on speaker", "Route in-game phone calls to the controller speaker.", VcSwitchChoices, "default", true),
        new("controller", "controller_cop_scanner", "Police scanner on speaker", "Route police radio chatter to the controller speaker.", VcSwitchChoices, "default", true),
        new("controller", "controller_light_bar", "Light bar effect", "Police lights on the light bar.", VcSwitchChoices, "default", true),
        new("controller", "controller_light_bar_color", "Light bar color", "Light bar color when not chased by police.", ["default", "blue", "red", "amber", "magenta", "green", "purple", "white"], "default", true),
        new("controller", "controller_light_bar_jason", "Jason's light bar color", "Light bar color while playing Jason.", ["default", "blue", "red", "amber", "magenta", "green", "purple", "white"], "default", true),
        new("controller", "controller_light_bar_lucia", "Lucia's light bar color", "Light bar color while playing Lucia.", ["default", "blue", "red", "amber", "magenta", "green", "purple", "white"], "default", true),
        new("controller", "controller_wanted_stars", "Wanted stars light bar", "Flash the light bar red/blue when wanted.", VcSwitchChoices, "default", true),

        // Controls — Touchpad
        new("controller", "controller_touchpad", "Touchpad", "Enable DualSense touchpad support.", VcSwitchChoices, "default", true),
        new("controller", "controller_touchpad_sensitivity", "Touchpad sensitivity", "Cursor/swipe sensitivity on the touchpad.", ["default", "0.25", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0"], "default", true),
        new("controller", "controller_touchpad_invert", "Invert touchpad", "Invert touchpad swipe direction.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_up", "Swipe up", "Action when swiping up on the touchpad.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_up_hold", "Swipe up (hold)", "Hold action when swiping up.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_down", "Swipe down", "Action when swiping down on the touchpad.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_down_hold", "Swipe down (hold)", "Hold action when swiping down.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_left", "Swipe left", "Action when swiping left on the touchpad.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_left_hold", "Swipe left (hold)", "Hold action when swiping left.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_right", "Swipe right", "Action when swiping right on the touchpad.", VcSwitchChoices, "default", true),
        new("controller", "controller_swipe_right_hold", "Swipe right (hold)", "Hold action when swiping right.", VcSwitchChoices, "default", true),

        // Controls — Controller
        new("controller", "left_stick_sensitivity", "Left stick sensitivity", "Below 100% also lowers the top movement speed.", ["default", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0"], "default", true),
        new("controller", "left_stick_curve", "Left stick response", "Response curve for the left analog stick.", ["default", "linear", "smooth", "aggressive"], "default", true),
        new("controller", "right_stick_sensitivity", "Right stick sensitivity", "Below 100% also lowers the top turn speed.", ["default", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0"], "default", true),
        new("controller", "right_stick_curve", "Right stick response", "Response curve for the right analog stick.", ["default", "linear", "smooth", "aggressive"], "default", true),

        // Advanced — ALL 81 [untested] Engine Overrides from crates/larp-game/src/settings.rs
        new("untested", "alpha_transmission", "Light through thin surfaces", "Quality of light through thin surfaces (leaves, cloth).", VcQualityChoices, "default", true),
        new("untested", "async_compute_enabled", "Asynchronous compute (engine)", "Lets the title run work on its asynchronous compute queue.", VcSwitchChoices, "default", true),
        new("untested", "bvh_quality", "Ray-tracing structure quality", "Quality of the ray-tracing BVH structures.", VcQualityChoices, "default", true),
        new("untested", "damage_models_enabled", "Damage models", "Damage models of vehicles and objects.", VcSwitchChoices, "default", true),
        new("untested", "decal_quality", "Decal quality", "Quality of decals.", VcQualityChoices, "default", true),
        new("untested", "decoration_resolution_shift", "Decoration texture shift", "Resolution of decoration textures, as a power-of-two shift down.", ["default", "0", "1", "2", "3"], "default", true),
        new("untested", "deepsurface_quality", "Deep surface quality", "Quality of deep surfaces (snow, mud, sand that deforms).", VcQualityChoices, "default", true),
        new("untested", "desired_fps", "Desired frame rate", "A frame rate target the title keeps beside the cap.", ["default", "30", "40", "60", "90", "120"], "default", true),
        new("untested", "directional_screen_space_shadow_quality", "Sun screen-space shadows", "Quality of the sun's screen-space shadows.", VcQualityChoices, "default", true),
        new("untested", "directional_shadow_quality", "Sun shadow quality", "Quality of the sun's shadows.", VcQualityChoices, "default", true),
        new("untested", "fur_display_quality", "Fur display quality", "Quality of fur.", VcQualityChoices, "default", true),
        new("untested", "global_illumination_quality", "Global illumination quality", "Quality of global illumination.", VcQualityChoices, "default", true),
        new("untested", "graphics_quality_preset", "Graphics quality preset", "The title's graphics preset number.", ["default", "0", "1", "2", "3", "4"], "default", true),
        new("untested", "grass_lod", "Grass detail distance", "Distance scale of grass detail.", VcLodChoices, "default", true),
        new("untested", "hair_gpu_memory_budget", "Hair memory budget", "Memory budget of hair on the GPU.", VcQualityChoices, "default", true),
        new("untested", "hair_simulation_quality", "Hair simulation quality", "Quality of hair simulation.", VcQualityChoices, "default", true),
        new("untested", "imposter_quality", "Imposter quality", "Quality of flat stand-ins for distant objects.", VcQualityChoices, "default", true),
        new("untested", "lens_flares_screen_res_div_exponent", "Lens flare resolution shift", "Resolution of lens flares as a power-of-two division of the screen.", ["default", "0", "1", "2", "3"], "default", true),
        new("untested", "lighting_quality", "Lighting quality", "Quality of lighting.", VcQualityChoices, "default", true),
        new("untested", "local_shadow_quality", "Local shadow quality", "Quality of shadows of local lights.", VcQualityChoices, "default", true),
        new("untested", "lod_scale", "Object detail distance", "Distance scale of object detail.", VcLodChoices, "default", true),
        new("untested", "manual_mip_bias", "Texture level bias (engine)", "Texture level bias added by hand (below 0 sharper, above 0 blurrier).", ["default", "-1.0", "-0.5", "0", "0.5", "1.0"], "default", true),
        new("untested", "map_msaa", "Map multisampling", "Multisampling of the map.", VcSwitchChoices, "default", true),
        new("untested", "max_tex_upgrades_per_frame", "Texture upgrades a frame", "Max texture detail upgrades the streamer makes per frame.", ["default", "1", "2", "4", "8", "16"], "default", true),
        new("untested", "mirror_quality", "Mirror quality", "Quality of mirror reflections.", VcQualityChoices, "default", true),
        new("untested", "particle_quality", "Particle quality", "Quality of particles.", VcQualityChoices, "default", true),
        new("untested", "ped_max_texture_quality", "People texture limit", "Highest texture quality of pedestrians.", VcQualityChoices, "default", true),
        new("untested", "ped_prop_max_texture_quality", "People props texture limit", "Highest texture quality of pedestrian props.", VcQualityChoices, "default", true),
        new("untested", "pom_quality", "Parallax occlusion quality", "Quality of parallax occlusion mapping.", VcQualityChoices, "default", true),
        new("untested", "reflection_quality", "Reflection quality", "Quality of reflections.", VcQualityChoices, "default", true),
        new("untested", "rt_directional_shadows", "Ray-traced sun shadows", "Ray-traced shadows of the sun.", VcQualityChoices, "default", true),
        new("untested", "rt_dynamic_shadows", "Ray-traced moving shadows", "Ray-traced shadows of moving objects.", VcSwitchChoices, "default", true),
        new("untested", "rt_local_shadows", "Ray-traced local shadows", "Ray-traced shadows of local lights.", VcQualityChoices, "default", true),
        new("untested", "rt_lod_light_shadows", "Ray-traced distant lights", "Ray-traced shadows of distant lights.", VcSwitchChoices, "default", true),
        new("untested", "shadow_alpha_shadow_quality", "See-through shadow quality", "Quality of shadows of see-through surfaces.", VcQualityChoices, "default", true),
        new("untested", "shadow_alpha_tinted_shadows", "Tinted see-through shadows", "Tinted shadows of see-through surfaces.", VcSwitchChoices, "default", true),
        new("untested", "shadow_grass_shadows", "Grass shadows", "Quality of grass shadows.", VcQualityChoices, "default", true),
        new("untested", "shadow_long_shadows", "Long shadows", "Long shadows.", VcSwitchChoices, "default", true),
        new("untested", "shadow_particle_shadows", "Particle shadows", "Shadows of particles.", VcSwitchChoices, "default", true),
        new("untested", "shadow_soft_shadows", "Soft shadows", "Soft shadows.", VcQualityChoices, "default", true),
        new("untested", "sharpen_intensity", "Sharpening strength (adv.)", "A second sharpening strength of the advanced part.", ["default", "0", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("untested", "small_cull_threshold", "Small object cull size", "Size under which small objects are not drawn.", ["default", "0", "0.5", "1", "2", "4"], "default", true),
        new("untested", "ssro_sample_count", "Screen-space samples", "Samples of screen-space reflection and occlusion.", ["default", "1", "2", "4", "8", "16"], "default", true),
        new("untested", "subsurface_scatter_quality", "Subsurface scattering", "Quality of subsurface scattering (skin and the like).", VcQualityChoices, "default", true),
        new("untested", "tessellation", "Tessellation", "Tessellation level.", VcQualityChoices, "default", true),
        new("untested", "tex_lod_scale_buildings", "Texture distance, buildings", "Texture detail distance scale for buildings.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_global", "Texture distance, all", "Texture detail distance scale for all textures.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_hd", "Texture distance, HD models", "Texture detail distance scale for HD models.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_lod", "Texture distance, distant", "Texture detail distance scale for distant models.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_mat_high", "Texture distance, high mat.", "Texture detail distance scale for high-detail materials.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_mat_low", "Texture distance, low mat.", "Texture detail distance scale for low-detail materials.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_mat_med", "Texture distance, medium mat.", "Texture detail distance scale for medium-detail materials.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_objects", "Texture distance, objects", "Texture detail distance scale for objects.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_orphan_hd", "Texture distance, lone HD", "Texture detail distance scale for orphan HD models.", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_slod1", "Texture distance, far 1", "Texture detail distance scale for far models (level 1).", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_slod2", "Texture distance, far 2", "Texture detail distance scale for far models (level 2).", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_slod3", "Texture distance, far 3", "Texture detail distance scale for far models (level 3).", VcLodChoices, "default", true),
        new("untested", "tex_lod_scale_slod4", "Texture distance, far 4", "Texture detail distance scale for far models (level 4).", VcLodChoices, "default", true),
        new("untested", "texture_quality", "Texture quality (engine)", "Title texture quality level.", VcQualityChoices, "default", true),
        new("untested", "texture_streaming_quality", "Texture streaming quality", "Quality of texture streaming.", VcQualityChoices, "default", true),
        new("untested", "timecycle_quality", "Time-of-day quality", "Quality of time-of-day effects.", VcQualityChoices, "default", true),
        new("untested", "transfer_queues_enabled", "Transfer queues", "Lets the title use its transfer queues.", VcSwitchChoices, "default", true),
        new("untested", "tree_quality", "Tree quality", "Quality of trees.", VcQualityChoices, "default", true),
        new("untested", "tree_tessellation_enabled", "Tree tessellation", "Tessellation of trees.", VcSwitchChoices, "default", true),
        new("untested", "vehicle_hd_count", "High-detail vehicles", "Vehicles in high detail at once.", ["default", "4", "8", "12", "16", "24", "32"], "default", true),
        new("untested", "vehicle_lod_bias", "Vehicle detail bias", "Detail bias of vehicles.", ["-1.0", "default", "0", "0.5", "1.0"], "default", true),
        new("untested", "vehicle_max_texture_quality", "Vehicle texture limit", "Highest texture quality of vehicles.", VcQualityChoices, "default", true),
        new("untested", "volumetrics_lighting_quality", "Volumetric lighting quality", "Quality of lighting of volumetric effects.", VcQualityChoices, "default", true),
        new("untested", "volumetrics_quality", "Volumetrics quality", "Quality of volumetric effects (fog, light shafts).", VcQualityChoices, "default", true),
        new("untested", "volumetrics_raymarch_resolution_unclamped", "Volumetric full resolution", "Ray marching of volumetric effects at unclamped resolution.", VcSwitchChoices, "default", true),
        new("untested", "vrs_enabled", "Variable-rate shading", "Variable-rate shading.", VcSwitchChoices, "default", true),
        new("untested", "water_lighting_quality", "Water lighting quality", "Quality of lighting of water.", VcQualityChoices, "default", true),
        new("untested", "water_quality", "Water quality", "Quality of water.", VcQualityChoices, "default", true),
        new("untested", "water_reflection_res_x", "Water reflection width", "Width of water reflections.", ["default", "256", "512", "1024", "2048"], "default", true),
        new("untested", "water_reflection_res_y", "Water reflection height", "Height of water reflections.", ["default", "256", "512", "1024", "2048"], "default", true),
        new("untested", "water_reflection_ssr", "Water screen-space reflection", "Screen-space reflections on water.", VcSwitchChoices, "default", true),
        new("untested", "water_simulation_quality", "Water simulation quality", "Quality of water simulation.", VcQualityChoices, "default", true),
        new("untested", "water_surface_wave_sim_quality", "Water wave simulation", "Quality of water surface wave simulation.", VcQualityChoices, "default", true),
        new("untested", "water_tessellation_quality", "Water tessellation", "Tessellation of water.", VcQualityChoices, "default", true),
        new("untested", "weapon_max_texture_quality", "Weapon texture limit", "Highest texture quality of weapons.", VcQualityChoices, "default", true),
        new("untested", "world_height_shadow_quality", "Height-map shadow quality", "Quality of world height-map shadows.", VcQualityChoices, "default", true),
    ];

    private static string ReadExtraArgValue(string extraArgs, string flag)
    {
        var m = Regex.Match(extraArgs ?? "", $@"(?:^|\s){Regex.Escape(flag)}\s+(\S+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    private static string SetExtraArgValue(string extraArgs, string flag, string value)
    {
        var cleaned = Regex.Replace(extraArgs ?? "", $@"(?:^|\s){Regex.Escape(flag)}\s+\S+", "", RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(value)) return cleaned;
        return string.IsNullOrWhiteSpace(cleaned) ? $"{flag} {value.Trim()}" : $"{cleaned} {flag} {value.Trim()}";
    }

    private static void SetEnvOrRemove(Dictionary<string, string> env, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("default", StringComparison.OrdinalIgnoreCase))
            env.Remove(key);
        else
            env[key] = value.Trim();
    }

    private static List<SettingsControlRow> SortByGroupOrder(List<(string Group, SettingsControlRow Row)> items, string[] order) =>
        items.OrderBy(i =>
        {
            var idx = Array.FindIndex(order, o => o.Equals(i.Group, StringComparison.OrdinalIgnoreCase));
            return idx >= 0 ? idx : order.Length;
        }).Select(i => i.Row).ToList();

    private TextBox BuildSettingsTextBox(string current, string placeholder, string tip) => new()
    {
        Style = (Style)FindResource("ModernTextBox"),
        Width = 225,
        Height = 32,
        Padding = new Thickness(10, 4, 10, 4),
        Text = current,
        ToolTip = $"{tip} ({placeholder})",
    };

    private void ShowVodkaContinuedGameSettings(RunnerProfile profile, string path, Action<string> log)
    {
        var parsed = IniSettingsSchema.ParseFile(path);
        var seenKeys = new HashSet<string>(parsed.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);

        var merged = new List<IniSettingsSchema.SettingEntry>(parsed);
        foreach (var builtin in VcBuiltinEntries)
            if (seenKeys.Add(builtin.Key))
                merged.Add(builtin);

        var launchOpts = _launchStore.Get(profile.Id);
        var curEnv = launchOpts?.Env ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var curArgs = launchOpts?.ExtraArgs ?? "";
        string Env(string k, string fb = "default") => curEnv.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fb;

        var hasUltimate = Env("LARP_OWNED", "").Contains(VcUltimateId, StringComparison.OrdinalIgnoreCase);
        var hasViceCity = Env("LARP_OWNED", "").Contains(VcViceCityId, StringComparison.OrdinalIgnoreCase);
        var hasSkipIntro = VodkaArgs(curArgs).Contains(VodkaSkipIntroArg);

        // Launcher-level controls (persisted directly to _launchStore env vars / CLI args!)
        var resBox = BuildSettingsCombo(VodkaResolutions.Select(r => r.Tag).ToArray(), _config.Resolution.GetValueOrDefault(profile.Id, "default"), "LARP_RESOLUTION passed on launch.");
        var nativeBox = VodkaContinuedNativeBox(profile);
        var skipIntroBox = new CheckBox { Content = "Enabled", IsChecked = hasSkipIntro, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var dlcUltimateBox = new CheckBox { Content = "Enabled", IsChecked = hasUltimate, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var dlcViceCityBox = new CheckBox { Content = "Enabled", IsChecked = hasViceCity, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };

        var dlssPresetBox = BuildSettingsCombo(["default", "M", "L", "K", "J"], Env("LARP_DLSS_PRESET"), "LARP_DLSS_PRESET");
        var rrPresetBox = BuildSettingsCombo(["auto", "F", "E", "D", "default"], Env("LARP_RR_PRESET", "auto"), "LARP_RR_PRESET");
        var dlssInt8Box = BuildSettingsCombo(["off", "auto-precision", "auto-performance", "m-int8", "m-perf", "l-int8", "l-perf"], Env("LARP_DLSS_INT8", "off"), "LARP_DLSS_INT8 (RTX 20/30)");

        var ultrawideBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_ULTRAWIDE"), "LARP_ULTRAWIDE");
        var noLetterboxBox = BuildSettingsCombo(["default", "1"], Env("LARP_NO_LETTERBOX"), "LARP_NO_LETTERBOX");
        var vsyncEnvBox = BuildSettingsCombo(["default", "1"], Env("LARP_VSYNC"), "LARP_VSYNC");
        var hideBannerBox = BuildSettingsCombo(["default", "1"], Env("LARP_HIDE_PIPELINE_BANNER"), "LARP_HIDE_PIPELINE_BANNER");

        var dsInputVal = Env("LARP_DS_SDL") == "1" ? "sdl" : Env("LARP_DUALSENSE") == "native" ? "native" : "auto";
        var dsInputBox = BuildSettingsCombo(["auto", "native", "sdl"], dsInputVal, "LARP_DUALSENSE / LARP_DS_SDL");
        var dsTriggersBox = BuildSettingsCombo(["default", "0"], Env("LARP_DS_TRIGGERS"), "LARP_DS_TRIGGERS (default = on for PS5 pads)");
        var dsTriggerStrengthBox = BuildSettingsCombo(["default", "strong", "medium", "weak", "off"], Env("LARP_DS_TRIGGER_STRENGTH"), "LARP_DS_TRIGGER_STRENGTH");
        var dsLightbarBox = BuildSettingsCombo(["dynamic", "off", "blue", "red", "amber", "magenta", "white"], Env("LARP_DS_LIGHTBAR", "dynamic"), "LARP_DS_LIGHTBAR");
        var dsHapticsBox = BuildSettingsCombo(["default", "0"], Env("LARP_DS_HAPTICS"), "LARP_DS_HAPTICS (default = on for USB DualSense)");

        var gameLangBox = BuildSettingsCombo(["auto", "en-US", "fr-FR", "de-DE", "it-IT", "es-ES", "es-MX", "pt-BR", "pt-PT", "ru-RU", "pl-PL", "ko-KR", "zh-CN", "zh-TW"], Env("LARP_GAME_LANGUAGE", "auto"), "LARP_GAME_LANGUAGE");
        var steadierSoundBox = new CheckBox { Content = "Enabled", IsChecked = Env("LARP_AUDIO_MMCSS", "") == "1", FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var weatherFixBox = new CheckBox { Content = "Enabled", IsChecked = Env("LARP_WEATHER_FIX", "") == "1", FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var rainFixBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_RAIN_FIX"), "LARP_RAIN_FIX");

        var asyncComputeBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_ASYNC_COMPUTE"), "LARP_ASYNC_COMPUTE (takes effect with 5 rendering threads)");
        var resizableBarBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_RESIZABLE_BAR"), "LARP_RESIZABLE_BAR — lets CPU write straight into GPU memory. Turn off (0) if the game crashes or stutters.");
        var pathTracingBox = new CheckBox { Content = "Enabled", IsChecked = Env("VODKA_PT_FULL", "") == "1", FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var subrenderBox = BuildSettingsCombo(["default", "5", "6", "7", "8"], Env("LARP_SUBRENDER_WORKERS"), "LARP_SUBRENDER_WORKERS");
        var lazyPipelinesBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_LAZY_PIPELINES"), "LARP_LAZY_PIPELINES");
        var dredBox = BuildSettingsCombo(["default", "1"], Env("LARP_D3D12_DRED"), "LARP_D3D12_DRED (GPU crash diagnostics)");

        var streamBudgetBox = BuildSettingsTextBox(ReadExtraArgValue(curArgs, "--stream-budget"), "Default (min 512 MB)", "--stream-budget <MB> CLI flag");
        var cardBudgetBox = BuildSettingsTextBox(ReadExtraArgValue(curArgs, "--card-budget"), "Default (min 512 MB)", "--card-budget <MB> CLI flag");
        var keptMipsBox = BuildSettingsTextBox(Env("LARP_KEPT_MIPS_MB", ""), "Auto (MiB)", "LARP_KEPT_MIPS_MB");
        var mipBiasBox = BuildSettingsTextBox(Env("LARP_MIP_BIAS", ""), "Default (e.g. -0.5)", "LARP_MIP_BIAS");
        var dstorageBox = BuildSettingsTextBox(Env("LARP_DSTORAGE_CACHE_GB", ""), "Default 16 (GB)", "LARP_DSTORAGE_CACHE_GB");

        var allowTearingBox = BuildSettingsCombo(["default", "1"], Env("LARP_NO_TEARING"), "LARP_NO_TEARING (1 = disable tearing)");

        // Low-level GPU/memory engine overrides from crates/larp-gpu
        var aliasShareBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_ALIAS_SHARE"), "LARP_ALIAS_SHARE");
        var fedDirectBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_FED_DIRECT"), "LARP_FED_DIRECT");
        var pcIdleTargetsBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_PC_IDLE_TARGETS"), "LARP_PC_IDLE_TARGETS (Native: move idle targets to RAM when VRAM is full)");
        var coresBox = BuildSettingsCombo(["default", "fast"], Env("LARP_CORES"), "LARP_CORES=fast (Native: keep game on fastest / largest-cache cores)");
        var fgCarFixBox = BuildSettingsCombo(["default", "0", "1"], Env("LARP_FG_CAR_FIX"), "LARP_FG_CAR_FIX");
        var killsGoOnBox = BuildSettingsCombo(["default", "all"], Env("LARP_KILLS_GO_ON"), "LARP_KILLS_GO_ON");
        var nativeRadeonBox = BuildSettingsCombo(["default", "1"], Env("LARP_NATIVE_RADEON"), "LARP_NATIVE_RADEON=1 (allows Native renderer on RX 6000/7000)");
        var copyAdmitBox = BuildSettingsTextBox(Env("LARP_COPY_ADMIT_RESERVE_MB", ""), "Default (MB)", "LARP_COPY_ADMIT_RESERVE_MB");
        var wcHeapCheckBox = BuildSettingsCombo(["default", "1"], Env("LARP_WCHEAP_FINAL_CHECK"), "LARP_WCHEAP_FINAL_CHECK");
        var memLogBox = BuildSettingsCombo(["default", "1"], Env("LARP_MEM_LOG"), "LARP_MEM_LOG");

        var graphicsItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Image quality", BuildIniSettingRow("DLSS SR preset", "LARP_DLSS_PRESET — M/L Transformer Gen 2, K/J Gen 1.", dlssPresetBox, "dlss preset env", "Image quality")),
            ("Image quality", BuildIniSettingRow("DLSS RR preset", "LARP_RR_PRESET — Ray Reconstruction model preset.", rrPresetBox, "rr preset ray reconstruction env", "Image quality")),
            ("Experimental", BuildIniSettingRow("Path tracing", "VODKA_PT_FULL=1 — full path tracing (NVIDIA RTX + Legacy renderer; pauses Neural Rendering).", pathTracingBox, "path tracing pt vodka_pt_full env", "Experimental")),
        };
        var displayItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Screen", BuildIniSettingRow("Resolution", "LARP_RESOLUTION passed when starting Vodka Continued.", resBox, "resolution display", "Screen")),
            ("Screen", BuildIniSettingRow("Ultrawide (uw-options.ini)", "LARP_ULTRAWIDE — applies when Resolution is Auto.", ultrawideBox, "ultrawide env", "Screen")),
            ("Screen", BuildIniSettingRow("Remove letterboxing", "LARP_NO_LETTERBOX — removes black bars in cutscenes.", noLetterboxBox, "letterbox env", "Screen")),
            ("Screen", BuildIniSettingRow("VSync (launch env)", "LARP_VSYNC — forces vertical sync at launch.", vsyncEnvBox, "vsync env", "Screen")),
            ("Overlays", BuildIniSettingRow("Hide shader progress bar", "LARP_HIDE_PIPELINE_BANNER — hides on-screen shader bar.", hideBannerBox, "shader progress banner env", "Overlays")),
        };
        var controlsItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Controller", BuildIniSettingRow("PlayStation controller input", "LARP_DUALSENSE / LARP_DS_SDL — Auto, Native or SDL.", dsInputBox, "dualsense sdl playstation env", "Controller")),
            ("DualSense", BuildIniSettingRow("Adaptive triggers (launch)", "LARP_DS_TRIGGERS — set 0 to turn off.", dsTriggersBox, "triggers dualsense env", "DualSense")),
            ("DualSense", BuildIniSettingRow("Trigger strength (launch)", "LARP_DS_TRIGGER_STRENGTH.", dsTriggerStrengthBox, "trigger strength env", "DualSense")),
            ("DualSense", BuildIniSettingRow("Light bar (launch)", "LARP_DS_LIGHTBAR.", dsLightbarBox, "lightbar env", "DualSense")),
            ("DualSense", BuildIniSettingRow("Haptic feedback (launch)", "LARP_DS_HAPTICS — set 0 to turn off (USB required).", dsHapticsBox, "haptics dualsense env", "DualSense")),
        };
        var gameItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("General", BuildIniSettingRow("Native PC renderer", "Experimental Windows executable generated from your copy.", nativeBox, "native pc renderer", "General")),
            ("General", BuildIniSettingRow("Game language", "LARP_GAME_LANGUAGE passed on launch.", gameLangBox, "language env", "General")),
            ("General", BuildIniSettingRow("Skip intro", "Skips startup intro videos when launching.", skipIntroBox, "skip intro", "General")),
            ("Fixes", BuildIniSettingRow("Steadier sound", "LARP_AUDIO_BUFFER_MS=150 & LARP_AUDIO_MMCSS=1.", steadierSoundBox, "audio sound crackle env", "Fixes")),
            ("Fixes", BuildIniSettingRow("Dynamic weather fix (exp.)", "LARP_WEATHER_FIX — turn off during hurricane mission.", weatherFixBox, "weather fix env", "Fixes")),
            ("Fixes", BuildIniSettingRow("Rain fix (exp.)", "LARP_RAIN_FIX — restores free-roam rain.", rainFixBox, "rain fix env", "Fixes")),
            ("Owned content", BuildIniSettingRow("DLC: Ultimate Edition", "Adds Ultimate Edition entitlement to LARP_OWNED.", dlcUltimateBox, "dlc ultimate edition owned", "Owned content")),
            ("Owned content", BuildIniSettingRow("DLC: Vice City Pack", "Adds Vice City Pack entitlement to LARP_OWNED.", dlcViceCityBox, "dlc vice city pack owned", "Owned content")),
        };
        var advancedItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Rendering", BuildIniSettingRow("DLSS INT8 Acceleration (RTX 20/30)", "LARP_DLSS_INT8 — faster DLSS & native FG on RTX 20/30.", dlssInt8Box, "dlss int8 env", "Rendering")),
            ("Performance", BuildIniSettingRow("Resizable BAR", "LARP_RESIZABLE_BAR — lets the CPU write straight into GPU memory. Turn off (0) if the game crashes or stutters.", resizableBarBox, "resizable bar rebar sam cvv vram env", "Performance")),
            ("Performance", BuildIniSettingRow("Async compute queue", "LARP_ASYNC_COMPUTE — runs GPU work in parallel (5 workers).", asyncComputeBox, "async compute env", "Performance")),
            ("Performance", BuildIniSettingRow("Rendering threads", "LARP_SUBRENDER_WORKERS (default = Auto).", subrenderBox, "subrender workers threads env", "Performance")),
            ("Performance", BuildIniSettingRow("Lazy pipeline compilation", "LARP_LAZY_PIPELINES — faster start, stutter in new areas.", lazyPipelinesBox, "lazy pipelines shaders env", "Performance")),
            ("Performance", BuildIniSettingRow("GPU crash diagnostics (DRED)", "LARP_D3D12_DRED=1 — extra crash details, slight FPS cost.", dredBox, "dred crash diagnostics env", "Performance")),
            ("Memory", BuildIniSettingRow("Texture streaming budget (MB)", "--stream-budget <MB> CLI flag (min 512, e.g. 8192). Blank = Default.", streamBudgetBox, "stream budget vram mb", "Memory")),
            ("Memory", BuildIniSettingRow("VRAM limit (MB)", "--card-budget <MB> CLI flag (min 512, e.g. 14336). Blank = Default.", cardBudgetBox, "card budget vram limit mb", "Memory")),
            ("Memory", BuildIniSettingRow("Texture cache (MiB)", "LARP_KEPT_MIPS_MB — extra VRAM reserved for textures.", keptMipsBox, "kept mips texture cache mb env", "Memory")),
            ("Memory", BuildIniSettingRow("Texture LOD bias", "LARP_MIP_BIAS — negative values (-0.5) sharpen textures.", mipBiasBox, "mip bias lod env", "Memory")),
            ("Memory", BuildIniSettingRow("DirectStorage cache size (GB)", "LARP_DSTORAGE_CACHE_GB — disk cache for faster loading.", dstorageBox, "directstorage dstorage cache gb env", "Memory")),
            ("Presentation", BuildIniSettingRow("Disable tearing", "LARP_NO_TEARING=1 disables tearing when VSync is off.", allowTearingBox, "tearing vsync gsync freesync env", "Presentation")),
            ("Overrides", BuildIniSettingRow("Idle targets to RAM (Native)", "LARP_PC_IDLE_TARGETS=1 — moves unused render targets to system RAM when VRAM is full.", pcIdleTargetsBox, "idle targets ram vram native env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Fast / X3D CPU cores (Native)", "LARP_CORES=fast — pins game to P-cores or largest L3-cache cores.", coresBox, "cores fast x3d cpu native env", "Overrides")),
            ("Overrides", BuildIniSettingRow("FG car fix", "LARP_FG_CAR_FIX — frame generation vehicle fix override.", fgCarFixBox, "fg car fix env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Kills go on", "LARP_KILLS_GO_ON — keep-going override.", killsGoOnBox, "kills go on env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Allow Native on RX 6000/7000", "LARP_NATIVE_RADEON=1 — lets RDNA 2/3 GPUs try Native renderer.", nativeRadeonBox, "native radeon amd rdna env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Alias heap sharing", "LARP_ALIAS_SHARE — low-level GPU heap aliasing override.", aliasShareBox, "alias share vram heap env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Direct slab feeding", "LARP_FED_DIRECT — low-level direct slab memory path.", fedDirectBox, "fed direct slab env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Copy admit reserve (MB)", "LARP_COPY_ADMIT_RESERVE_MB — placement cap reserve (0 = stock).", copyAdmitBox, "copy admit reserve mb env", "Overrides")),
            ("Overrides", BuildIniSettingRow("WC heap integrity check", "LARP_WCHEAP_FINAL_CHECK=1 (debug overhead).", wcHeapCheckBox, "wcheap debug check env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Memory log", "LARP_MEM_LOG=1 logs memory stats in release builds.", memLogBox, "mem log debug env", "Overrides")),
        };

        var controls = new List<(IniSettingsSchema.SettingEntry Entry, ComboBox Box)>();
        foreach (var entry in merged)
        {
            if (VcLaunchManagedKeys.Contains(entry.Key)) continue;
            var current = entry.IsCommented ? "default" : entry.CurrentValue;
            var box = BuildSettingsCombo(entry.Choices, current, entry.Description);
            controls.Add((entry, box));

            string tabId;
            string group;
            if (VcLauncherPlacements.TryGetValue(entry.Key, out var placement))
            {
                tabId = placement.TabId;
                group = placement.Group;
            }
            else if (entry.Section.Equals("controller", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "controls";
                group = entry.Key.StartsWith("controller_swipe_", StringComparison.OrdinalIgnoreCase)
                    || entry.Key.StartsWith("controller_touchpad", StringComparison.OrdinalIgnoreCase)
                    ? "Touchpad"
                    : entry.Key.StartsWith("controller_speaker", StringComparison.OrdinalIgnoreCase)
                      || entry.Key.StartsWith("controller_light_bar", StringComparison.OrdinalIgnoreCase)
                      || entry.Key.Contains("mute_button", StringComparison.OrdinalIgnoreCase)
                      || entry.Key.Contains("wanted_stars", StringComparison.OrdinalIgnoreCase)
                      || entry.Key.Contains("cop_scanner", StringComparison.OrdinalIgnoreCase)
                        ? "Sound and light"
                        : entry.Key.StartsWith("controller_trigger", StringComparison.OrdinalIgnoreCase)
                          || entry.Key.StartsWith("controller_vibration", StringComparison.OrdinalIgnoreCase)
                          || entry.Key.StartsWith("controller_haptics", StringComparison.OrdinalIgnoreCase)
                          || entry.Key.Equals("controller_connection", StringComparison.OrdinalIgnoreCase)
                            ? "DualSense"
                            : "Other";
            }
            else if (entry.Section.Equals("untested", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "advanced";
                group = "Engine overrides";
            }
            else if (entry.Section.Equals("picture", StringComparison.OrdinalIgnoreCase) || entry.Section.Length == 0)
            {
                tabId = "graphics";
                group = "Detail";
            }
            else
            {
                tabId = "advanced";
                group = IniSettingsSchema.PrettifyKey(entry.Section);
            }

            var row = BuildIniSettingRow(entry.Label, entry.Description, box, $"{entry.Key} {entry.Section}", group);
            switch (tabId)
            {
                case "graphics": graphicsItems.Add((group, row)); break;
                case "display": displayItems.Add((group, row)); break;
                case "controls": controlsItems.Add((group, row)); break;
                case "game": gameItems.Add((group, row)); break;
                default: advancedItems.Add((group, row)); break;
            }
        }

        var sections = new List<SettingsSectionTab>
        {
            new("graphics", "Graphics", "Preset, image quality, DLSS presets, frame generation, input delay, detail, effects, and neural rendering.", "\uE706", SortByGroupOrder(graphicsItems, VcGraphicsGroupOrder)),
            new("display", "Display", "Screen, resolution, ultrawide, letterboxing, VSync, HDR10, and overlays.", "\uE7F4", SortByGroupOrder(displayItems, VcDisplayGroupOrder)),
            new("controls", "Controls", "Mouse, keyboard, DualSense, sound & light, touchpad, and controller bindings.", "\uE7FC", SortByGroupOrder(controlsItems, VcControlsGroupOrder)),
            new("game", "Game", "Native PC renderer, language, skip intro, camera, fixes, and owned DLC content.", "\uE74C", SortByGroupOrder(gameItems, VcGameGroupOrder)),
            new("advanced", "Advanced", "Rendering, performance, memory budgets, presentation, low-level overrides, and all 81 [untested] engine overrides.", "\uE90F", SortByGroupOrder(advancedItems, VcAdvancedGroupOrder)),
        };

        var totalCount = controls.Count + 35;
        var note = $"Showing {totalCount} settings ({parsed.Count} from settings.ini + all 81 engine overrides + LARP_* / CLI launch options). You can change other settings in-game by pressing F10.";

        var win = ShowSidebarSettingsDialog(
            "Vodka Continued — Game Settings",
            path,
            note,
            sections,
            onSave: status =>
            {
                try
                {
                    _config.Resolution[profile.Id] = SelectedComboTag(resBox);
                    _configService.Save(_config);
                    SetVodkaSkipIntro(profile, skipIntroBox.IsChecked == true);

                    var updatedOpts = _launchStore.Get(profile.Id);
                    var env = new Dictionary<string, string>(updatedOpts?.Env ?? new(), StringComparer.OrdinalIgnoreCase);
                    var extraArgs = updatedOpts?.ExtraArgs ?? "";

                    var ids = new List<string>();
                    if (dlcUltimateBox.IsChecked == true) ids.Add(VcUltimateId);
                    if (dlcViceCityBox.IsChecked == true) ids.Add(VcViceCityId);
                    if (ids.Count > 0) env["LARP_OWNED"] = string.Join(",", ids);
                    else env.Remove("LARP_OWNED");

                    SetEnvOrRemove(env, "LARP_DLSS_PRESET", SelectedComboTag(dlssPresetBox));
                    var rr = SelectedComboTag(rrPresetBox, "auto");
                    if (rr == "auto") env.Remove("LARP_RR_PRESET"); else env["LARP_RR_PRESET"] = rr;
                    var int8 = SelectedComboTag(dlssInt8Box, "off");
                    if (int8 == "off") env.Remove("LARP_DLSS_INT8"); else env["LARP_DLSS_INT8"] = int8;

                    SetEnvOrRemove(env, "LARP_ULTRAWIDE", SelectedComboTag(ultrawideBox));
                    SetEnvOrRemove(env, "LARP_NO_LETTERBOX", SelectedComboTag(noLetterboxBox));
                    SetEnvOrRemove(env, "LARP_VSYNC", SelectedComboTag(vsyncEnvBox));
                    SetEnvOrRemove(env, "LARP_HIDE_PIPELINE_BANNER", SelectedComboTag(hideBannerBox));

                    var ds = SelectedComboTag(dsInputBox, "auto");
                    if (ds == "auto") { env.Remove("LARP_DUALSENSE"); env.Remove("LARP_DS_SDL"); }
                    else if (ds == "native") { env["LARP_DUALSENSE"] = "native"; env["LARP_DS_SDL"] = "0"; }
                    else { env["LARP_DUALSENSE"] = "auto"; env["LARP_DS_SDL"] = "1"; }

                    SetEnvOrRemove(env, "LARP_DS_TRIGGERS", SelectedComboTag(dsTriggersBox));
                    SetEnvOrRemove(env, "LARP_DS_TRIGGER_STRENGTH", SelectedComboTag(dsTriggerStrengthBox));
                    var lb = SelectedComboTag(dsLightbarBox, "dynamic");
                    if (lb == "dynamic") env.Remove("LARP_DS_LIGHTBAR"); else env["LARP_DS_LIGHTBAR"] = lb;
                    SetEnvOrRemove(env, "LARP_DS_HAPTICS", SelectedComboTag(dsHapticsBox));

                    var lang = SelectedComboTag(gameLangBox, "auto");
                    if (lang == "auto") env.Remove("LARP_GAME_LANGUAGE"); else env["LARP_GAME_LANGUAGE"] = lang;

                    if (steadierSoundBox.IsChecked == true) { env["LARP_AUDIO_BUFFER_MS"] = "150"; env["LARP_AUDIO_MMCSS"] = "1"; }
                    else { env.Remove("LARP_AUDIO_BUFFER_MS"); env.Remove("LARP_AUDIO_MMCSS"); }
                    if (weatherFixBox.IsChecked == true) env["LARP_WEATHER_FIX"] = "1"; else env.Remove("LARP_WEATHER_FIX");
                    SetEnvOrRemove(env, "LARP_RAIN_FIX", SelectedComboTag(rainFixBox));

                    if (pathTracingBox.IsChecked == true)
                    {
                        env["VODKA_PT_FULL"] = "1";
                        env["LARP_UPSCALER"] = "dlss";
                        env["LARP_FRAME_GENERATION"] = "off";
                    }
                    else
                    {
                        env.Remove("VODKA_PT_FULL");
                        env.Remove("LARP_UPSCALER");
                        env.Remove("LARP_FRAME_GENERATION");
                    }

                    SetEnvOrRemove(env, "LARP_RESIZABLE_BAR", SelectedComboTag(resizableBarBox));
                    SetEnvOrRemove(env, "LARP_ASYNC_COMPUTE", SelectedComboTag(asyncComputeBox));
                    SetEnvOrRemove(env, "LARP_SUBRENDER_WORKERS", SelectedComboTag(subrenderBox));
                    SetEnvOrRemove(env, "LARP_LAZY_PIPELINES", SelectedComboTag(lazyPipelinesBox));
                    SetEnvOrRemove(env, "LARP_D3D12_DRED", SelectedComboTag(dredBox));

                    SetEnvOrRemove(env, "LARP_KEPT_MIPS_MB", keptMipsBox.Text);
                    SetEnvOrRemove(env, "LARP_MIP_BIAS", mipBiasBox.Text);
                    SetEnvOrRemove(env, "LARP_DSTORAGE_CACHE_GB", dstorageBox.Text);
                    SetEnvOrRemove(env, "LARP_NO_TEARING", SelectedComboTag(allowTearingBox));

                    SetEnvOrRemove(env, "LARP_PC_IDLE_TARGETS", SelectedComboTag(pcIdleTargetsBox));
                    SetEnvOrRemove(env, "LARP_CORES", SelectedComboTag(coresBox));
                    SetEnvOrRemove(env, "LARP_FG_CAR_FIX", SelectedComboTag(fgCarFixBox));
                    SetEnvOrRemove(env, "LARP_KILLS_GO_ON", SelectedComboTag(killsGoOnBox));
                    SetEnvOrRemove(env, "LARP_NATIVE_RADEON", SelectedComboTag(nativeRadeonBox));
                    SetEnvOrRemove(env, "LARP_ALIAS_SHARE", SelectedComboTag(aliasShareBox));
                    SetEnvOrRemove(env, "LARP_FED_DIRECT", SelectedComboTag(fedDirectBox));
                    SetEnvOrRemove(env, "LARP_COPY_ADMIT_RESERVE_MB", copyAdmitBox.Text);
                    SetEnvOrRemove(env, "LARP_WCHEAP_FINAL_CHECK", SelectedComboTag(wcHeapCheckBox));
                    SetEnvOrRemove(env, "LARP_MEM_LOG", SelectedComboTag(memLogBox));

                    extraArgs = SetExtraArgValue(extraArgs, "--stream-budget", streamBudgetBox.Text);
                    extraArgs = SetExtraArgValue(extraArgs, "--card-budget", cardBudgetBox.Text);

                    ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, path);
                    _launchStore.Set(profile.Id, new RunnerLaunchOptions { Env = env, ExtraArgs = extraArgs });
                    var launchErr = _launchStore.Save();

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
                    if (updates.Count > 0)
                        IniSettingsSchema.WriteUpdates(path, updates, keySections);

                    log($"Saved Vodka Continued game settings ({updates.Count} INI change(s) + launch env/CLI options).");
                    status.Text = launchErr == null
                        ? $"Saved {updates.Count} INI setting(s) and all launch env/CLI options."
                        : $"Saved settings.ini, but launch options could not be saved: {launchErr}";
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
                        status.Text = "settings.ini does not exist yet. Start Vodka Continued once first.";
                        return;
                    }
                    ProfileLaunchPaths.VerifyOutsideProfiles(SaveProfileRoot, path);
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                }
                catch (Exception ex) { status.Text = "Could not open file: " + ex.Message; }
            });

        win.ShowDialog();
    }
}
