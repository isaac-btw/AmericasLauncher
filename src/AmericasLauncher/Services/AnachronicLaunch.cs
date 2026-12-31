// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AmericasLauncher.Services;

/// <summary>
/// Prepares and starts the game of an Anachronic folder without opening Anachronic.exe. The choices stay in
/// Anachronic's own launcher.json, so a player who used Anachronic.exe before finds the same ones here.
/// </summary>
internal sealed class AnachronicLaunch(string root)
{
    internal const string GameExe = "game_scarlett_master.exe";
    private const string Title = "7952987A";
    private const string UltimateEdition = "9PN4LLBR8RCH", ViceCityPack = "9PLVSSH8849X";
    private const int KeptLogs = 5;

    /// <summary>One program of the preparation. <paramref name="Fetches"/>: it downloads somebody else's files.</summary>
    internal sealed record Step(string What, string Program, string[] Arguments, bool Fetches = false);

    private string Bin => Path.Combine(root, "bin");
    private string ConfigFile => Path.Combine(root, "launcher.json");
    internal string Program => Path.Combine(Bin, "larp.exe");
    private string Pack => Path.Combine(Bin, "render.pack");
    private string ShaderMaker => Path.Combine(Bin, "shadermaker.exe");

    // ---- Choices ----------------------------------------------------------------------------------------------

    internal static readonly (string Key, string Label, string Default, (string Value, string Text)[] Choices)[] Settings =
    [
        ("console", "Console mode (each has its own settings and saves)", "s", [("s", "Xbox Series S"), ("x", "Xbox Series X")]),
        ("rays", "Ray Reconstruction", "true", [("true", "On"), ("false", "Off")]),
        ("dlss", "DLSS model", "a", [("a", "Automatic"), ("j", "J"), ("k", "K"), ("l", "L"), ("m", "M")]),
        ("rr", "Ray Reconstruction model", "a", [("a", "Automatic"), ("d", "D"), ("e", "E"), ("f", "F")]),
        ("panel", "Frame rate at the start (F9)", "full", [("full", "Full"), ("mini", "Small"), ("off", "Off")]),
        ("mods", "Load mods", "true", [("true", "On"), ("false", "Off")]),
        ("ultimate", "I own the Ultimate Edition", "false", [("true", "Yes"), ("false", "No")]),
        ("viceCity", "I own the Vice City Pack", "false", [("true", "Yes"), ("false", "No")]),
    ];

    private JsonObject ReadConfig()
    {
        try
        {
            return File.Exists(ConfigFile) && JsonNode.Parse(File.ReadAllText(ConfigFile)) is JsonObject config ? config : new JsonObject();
        }
        catch (JsonException) { return new JsonObject(); }   // Anachronic.exe starts from its defaults then, too
    }

    private static string Text(JsonObject config, string key) => config[key] is JsonValue value ? value.ToString() : "";

    private static string Choice(JsonObject config, string key)
    {
        var setting = Settings.First(s => s.Key == key);
        var value = Text(config, key);
        return setting.Choices.Any(c => c.Value == value) ? value : setting.Default;
    }

    internal string Get(string key) => Choice(ReadConfig(), key);

    internal bool LicencesAccepted => Text(ReadConfig(), "accepted") == "true";

    /// <summary>Changes these entries and keeps every other one. The file is replaced whole or not at all.</summary>
    internal void Set(params (string Key, string Value)[] entries)
    {
        var config = ReadConfig();
        foreach (var (key, value) in entries)
            config[key] = value is "true" or "false" ? JsonValue.Create(value == "true") : JsonValue.Create(value);
        Replace(ConfigFile, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Replace(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".new", text);
        File.Move(file + ".new", file, overwrite: true);
    }

    // ---- Preparation ------------------------------------------------------------------------------------------

    /// <summary>What is wrong with the game folder, or null.</summary>
    internal static string? GameProblem(string? folder) =>
        string.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder, GameExe))
            ? "Set your Game Folder / Game Executable in Settings first."
            : !File.Exists(Path.Combine(folder, "shaders.rpf")) ? "There is no shaders.rpf in the Game Folder, so the game is not complete." : null;

    /// <summary>The release in the folder, as its program says it.</summary>
    internal string Version => FileVersionInfo.GetVersionInfo(Path.Combine(root, AnachronicPackage.Exe)).ProductVersion ?? "";

    /// <summary>Everything is there, and this release made it from this game.</summary>
    internal bool IsReady(string gameFolder, string version)
    {
        var config = ReadConfig();
        return File.Exists(Program) && File.Exists(Pack) && Text(config, "made") == version
            && string.Equals(Text(config, "game").TrimEnd('\\', '/'), gameFolder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What Anachronic.exe does under Get Ready, in its order. What is already there is checked and kept.</summary>
    internal IReadOnlyList<Step> Preparation(string gameFolder, string version, bool rtx, int processors)
    {
        var steps = new List<Step> { new("Microsoft's Direct3D 12 runtime", ShaderMaker, ["fetch", Bin, "direct3d"], Fetches: true) };
        if (rtx) steps.Add(new("NVIDIA's DLSS and Ray Reconstruction", ShaderMaker, ["fetch", Bin, "nvidia"], Fetches: true));
        steps.Add(new("your copy of the game", Path.Combine(Bin, "hustler.exe"), ["pc-program", Path.Combine(gameFolder, GameExe), Program, version]));
        steps.Add(new("the shaders", ShaderMaker, ["make", gameFolder, Pack, "--cache", Cache, "--threads", Math.Max(1, processors - 2).ToString()]));
        return steps;
    }

    private string Cache => Path.Combine(root, "cache");

    internal async Task PrepareAsync(string gameFolder, string version, bool rtx, Action<string> progress, Action<string> log, CancellationToken ct)
    {
        foreach (var step in Preparation(gameFolder, version, rtx, Environment.ProcessorCount))
        {
            if (step.Fetches && await RunAsync(step.Program, ["has", .. step.Arguments[1..]], _ => { }, ct) == 0) continue;
            progress($"Preparing {step.What}...");
            log($"Preparing {step.What}...");
            var last = "";
            var code = await RunAsync(step.Program, step.Arguments, line =>
            {
                last = line;
                // Lines like "640 of 37977 programs (1%)" come many times a second: they are the status, not the log.
                if (line.Contains(" of ", StringComparison.Ordinal)) progress($"Preparing {step.What}: {line}");
                else log(line);
            }, ct);
            if (code != 0) throw new InvalidOperationException($"Preparing {step.What} failed (code {code}). {last}");
        }
        foreach (var console in new[] { "s", "x" })
        {
            var settings = Path.Combine(Player(console), "settings.ini");
            if (!File.Exists(settings)) Replace(settings, FirstSettings(rtx));
        }
        Set(("game", gameFolder), ("made", version));
    }

    private Task<int> RunAsync(string program, IEnumerable<string> arguments, Action<string> line, CancellationToken ct) =>
        ProcessRunner.RunAsync(program, string.Join(' ', arguments.Select(Quote)), root,
            text => { if (text.Trim() is { Length: > 0 } said) line(said); }, ct, WithoutInherited([]));

    // A backslash before the closing quote would escape it ("E:\" is a game folder on its own drive).
    internal static string Quote(string argument) => $"\"{argument}{(argument.EndsWith('\\') ? "\\" : "")}\"";

    /// <summary>
    /// A new player starts with Anachronic's own preset "8 GB Fidelity". It needs DLSS, so another card starts plain.
    /// Everybody starts without the six picture effects, as in Anachronic 1.0.3; F10 in the game turns each one on.
    /// </summary>
    private static string FirstSettings(bool rtx) =>
        string.Join("\r\n", (string[])
        [
            "; Anachronic's settings. F10 in the game changes them.", "[picture]", "fast_simulation = on",
            .. rtx
                ? (string[])["resolution = 2560x1440", "upscaler = dlss", "upscaler_mode = balanced", "frame_generation = off", "directional_shadow_quality = ultra", "sun_shadow_distance = 300", "drawn_textures_limit = 1.5 GB"]
                : ["resolution = 1920x1080"],
            "motion_blur = off", "depth_of_field = off", "vignette = off", "aim_vignette = off", "dark_edges = off", "heat_haze = off",
            "",
        ]);

    // ---- Saves ------------------------------------------------------------------------------------------------

    internal string DataFolder(string console) => Path.Combine(root, console == "x" ? "data" : "data-series-s");
    private string Player(string console) => Path.Combine(DataFolder(console), Title);

    /// <summary>
    /// The first start with one console mode gets a copy of the other one's saves, as in Anachronic.exe. Saves that
    /// are already there are never touched, and a copy that stops halfway is not taken for a whole one.
    /// </summary>
    internal bool CopySavesOfOtherConsole(string console)
    {
        string mine = Path.Combine(Player(console), "saves"), other = Path.Combine(Player(console == "x" ? "s" : "x"), "saves");
        static bool HasFiles(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        if (HasFiles(mine) || !HasFiles(other)) return false;
        var part = mine + ".new";
        if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
        foreach (var file in Directory.EnumerateFiles(other, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(part, Path.GetRelativePath(other, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        if (Directory.Exists(mine)) Directory.Delete(mine, recursive: true);   // only empty folders, see above
        Directory.Move(part, mine);
        return true;
    }

    // ---- The game ---------------------------------------------------------------------------------------------

    /// <summary>What the game is told. A null takes away a variable the launcher itself was started with.</summary>
    internal Dictionary<string, string?> GameEnvironment(string gameFolder)
    {
        var config = ReadConfig();
        var console = Choice(config, "console");
        var panel = Choice(config, "panel");
        var env = new Dictionary<string, string?>
        {
            ["LARP_GAME_DIR"] = gameFolder,
            ["LARP_DATA_DIR"] = DataFolder(console),
            ["LARP_CACHE_DIR"] = Cache,
            ["LARP_MODS_DIR"] = Path.Combine(root, "mods"),
            ["LARP_DSTORAGE_CACHE_GB"] = "15",
            ["LARP_PERF_OVERLAY"] = panel == "off" ? "0" : panel,
            ["NO_COLOR"] = "1",
        };
        if (console == "s") env["LARP_CONSOLE"] = "series-s";
        if (Choice(config, "mods") == "false") env["LARP_NO_MODS"] = "1";
        var owned = new[] { ("ultimate", UltimateEdition), ("viceCity", ViceCityPack) }.Where(o => Choice(config, o.Item1) == "true").Select(o => o.Item2).ToArray();
        if (owned.Length > 0) env["LARP_OWNED"] = string.Join(',', owned);
        if (File.Exists(Path.Combine(Bin, "dlss", "nvngx_dlss.dll"))) env["LARP_PC_DLSS"] = "1";
        if (File.Exists(Path.Combine(Bin, "streamline", "sl.interposer.dll"))) env["LARP_PC_STREAMLINE"] = "1";
        if (File.Exists(Path.Combine(Bin, "dlss", "nvngx_dlssd.dll"))) env["LARP_RR"] = Choice(config, "rays") == "true" ? "on" : "off";
        foreach (var (name, key) in new[] { ("LARP_DLSS_PRESET", "dlss"), ("LARP_DLSS_RR_PRESET", "rr") })
            if (Choice(config, key) is var letter && letter != "a") env[name] = letter.ToUpperInvariant();
        return WithoutInherited(env);
    }

    private static Dictionary<string, string?> WithoutInherited(Dictionary<string, string?> env)
    {
        foreach (string name in Environment.GetEnvironmentVariables().Keys)
            if (name.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase) && !env.Keys.Contains(name, StringComparer.OrdinalIgnoreCase)) env[name] = null;
        return env;
    }

    /// <summary>A new logs\play.log; the earlier ones move up by one. Anachronic's crash reports are made from it.</summary>
    internal StreamWriter OpenLog()
    {
        var logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName;
        string Name(int n) => Path.Combine(logs, n == 0 ? "play.log" : $"play-{n}.log");
        for (var n = KeptLogs - 2; n >= 0; n--)
            if (File.Exists(Name(n))) File.Move(Name(n), Name(n + 1), overwrite: true);
        return new StreamWriter(new FileStream(Name(0), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
    }

    /// <summary>
    /// Runs the game until it is over and returns its exit code. The first time, the game starts itself anew once it
    /// knows what to prepare, so it is over only when no process of it is left.
    /// </summary>
    internal async Task<int> PlayAsync(string gameFolder, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(Cache);
        using var file = TextWriter.Synchronized(OpenLog());
        void Line(string line)
        {
            try { file.WriteLine(line); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the game goes on without its log */ }
            log(line);
        }
        var code = await ProcessRunner.RunInteractiveAsync(Program, "-skipToIIS", root, Line, _ => { }, ct,
            GameEnvironment(gameFolder), closeInput: true);
        while (await FindAgainAsync(ct) is { } again)
            using (again)
            {
                try
                {
                    await again.WaitForExitAsync(ct);
                    code = again.ExitCode;
                }
                catch (OperationCanceledException)
                {
                    try { again.Kill(entireProcessTree: true); } catch { /* already exited */ }
                    throw;
                }
            }
        return code;
    }

    private async Task<Process?> FindAgainAsync(CancellationToken ct)
    {
        for (var tries = 0; tries < 10; tries++)
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Program)))
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, Program, StringComparison.OrdinalIgnoreCase))
                    {
                        _ = process.SafeHandle;   // held open, so its exit code can be read later
                        return process;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It has just ended, or it belongs to another user.
                }
                process.Dispose();
            }
            await Task.Delay(500, ct);
        }
        return null;
    }
}
