// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using AmericasLauncher.Services;

// This program is also Anachronic's own programs: it is copied under their names, writes down how it was called
// and ends as the check wants.
var self = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
if (self is "larp" or "hustler" or "shadermaker")
{
    var folder = Path.GetDirectoryName(Path.GetDirectoryName(Environment.ProcessPath!))!;
    void Note(string text) => File.AppendAllText(Path.Combine(folder, "calls.txt"), text + "\n");
    var call = self + " " + string.Join('|', args);
    Note(call);
    if (self == "shadermaker" && args[0] == "has") return args[2] == "direct3d" ? 0 : 1;
    if (self == "hustler") File.WriteAllText(args[2], "program");
    if (self == "shadermaker" && args[0] == "make")
    {
        Console.WriteLine("640 of 37977 programs (1%), about 12 minutes left");
        if (File.Exists(Path.Combine(folder, "fail"))) { Console.Error.WriteLine("no room"); return 5; }
        File.WriteAllText(args[2], "pack");
    }
    if (self == "larp")
    {
        Note("console " + Environment.GetEnvironmentVariable("LARP_CONSOLE") + ", inherited " + Environment.GetEnvironmentVariable("LARP_CHECK_INHERITED"));
        Console.WriteLine("the game says hello");
        if (File.Exists(Path.Combine(folder, "stay"))) Thread.Sleep(60_000);
        if (File.Exists(Path.Combine(folder, "again")))
        {
            File.Delete(Path.Combine(folder, "again"));
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })!.Dispose();
            return 0;
        }
        Thread.Sleep(5000);   // longer than ProcessRunner waits for the rest of the first one's output
        return 7;
    }
    return 0;
}

static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
// A player's PC may have LARP_ variables of its own. They would show up in what the game is told.
foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(n => n.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToArray())
    Environment.SetEnvironmentVariable(name, null);
var root = Directory.CreateTempSubdirectory("anachronic launch test-");   // with spaces, as a player's folder may have
try
{
    string At(params string[] path) => Path.Combine([root.FullName, .. path]);
    void Put(string path, string text = "") { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }
    string[] Calls() { var all = File.ReadAllLines(At("calls.txt")); File.Delete(At("calls.txt")); return all; }

    Directory.CreateDirectory(At("bin"));
    foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory))
        if (!string.Equals(file, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) File.Copy(file, At("bin", Path.GetFileName(file)));
    foreach (var name in new[] { "hustler", "shadermaker" }) File.Copy(Environment.ProcessPath!, At("bin", name + ".exe"));
    var gameFolder = At("the game");
    Check(AnachronicLaunch.GameProblem("") != null && AnachronicLaunch.GameProblem(gameFolder) != null, "A missing game was accepted.");
    Put(Path.Combine(gameFolder, AnachronicLaunch.GameExe));
    Check(AnachronicLaunch.GameProblem(gameFolder)!.Contains("shaders.rpf"), "An incomplete game was accepted.");
    Put(Path.Combine(gameFolder, "shaders.rpf"));
    Check(AnachronicLaunch.GameProblem(gameFolder) == null, "A complete game was refused.");
    Check(AnachronicLaunch.Quote(@"E:\") == "\"E:\\\\\"", "A drive as game folder breaks the arguments.");

    // Anachronic.exe's own choices are read, and what this launcher does not know stays in the file.
    var game = new AnachronicLaunch(root.FullName);
    Check(game.Get("console") == "s" && game.Get("mods") == "true" && !game.LicencesAccepted, "Wrong choices without a file.");
    Put(At("launcher.json"), """{ "console": "x", "dlss": "m", "rr": "unknown", "ultimate": true, "somethingNew": [1, 2] }""");
    Check(game.Get("console") == "x" && game.Get("dlss") == "m" && game.Get("rr") == "a" && game.Get("ultimate") == "true", "Anachronic's choices were not read.");
    game.Set(("accepted", "true"), ("console", "s"));
    Check(game.LicencesAccepted && game.Get("console") == "s" && File.ReadAllText(At("launcher.json")).Contains("somethingNew"), "A change lost something.");

    // Preparation: a failure leaves it unprepared, then what is there is not fetched again, and an update prepares anew.
    Put(At("data-series-s", "7952987A", "settings.ini"), "mine");
    Put(At("fail"));
    var shown = new List<string>();
    var log = new List<string>();
    void Show(string text) { lock (shown) shown.Add(text); }
    void Log(string text) { lock (log) log.Add(text); }
    try { await game.PrepareAsync(gameFolder, "1.0.2", true, Show, Log, default); throw new Exception("A failed step was not noticed."); }
    catch (InvalidOperationException ex) { Check(ex.Message.Contains("code 5"), ex.Message); }
    Check(!game.IsReady(gameFolder, "1.0.2"), "Ready after a failure.");
    File.Delete(At("fail")); Calls();
    await game.PrepareAsync(gameFolder, "1.0.2", true, Show, Log, default);
    var threads = Math.Max(1, Environment.ProcessorCount - 2);
    string[] expected =
    [
        $"shadermaker has|{At("bin")}|direct3d", $"shadermaker has|{At("bin")}|nvidia", $"shadermaker fetch|{At("bin")}|nvidia",
        $"hustler pc-program|{Path.Combine(gameFolder, AnachronicLaunch.GameExe)}|{At("bin", "larp.exe")}|1.0.2",
        $"shadermaker make|{gameFolder}|{At("bin", "render.pack")}|--cache|{At("cache")}|--threads|{threads}",
    ];
    var calls = Calls();
    Check(calls.SequenceEqual(expected), "Unexpected steps:\n" + string.Join('\n', calls));
    Check(shown.Any(s => s.Contains("(1%)")) && !log.Any(s => s.Contains("(1%)")), "The progress is not the status alone.");
    Check(game.IsReady(gameFolder, "1.0.2") && !game.IsReady(gameFolder, "1.0.3") && !game.IsReady(At("other game"), "1.0.2"), "Wrong idea of what is prepared.");
    Check(File.ReadAllText(At("data-series-s", "7952987A", "settings.ini")) == "mine", "The player's settings were replaced.");
    var first = File.ReadAllText(At("data", "7952987A", "settings.ini"));
    Check(first.Contains("resolution = 2560x1440\r\nupscaler = dlss") && first.Contains("drawn_textures_limit = 1.5 GB"), "The first settings are not the 8 GB Fidelity preset.");
    Check(new[] { "motion_blur", "depth_of_field", "vignette", "aim_vignette", "dark_edges", "heat_haze" }.All(e => first.Contains($"\r\n{e} = off\r\n")), "A new player does not start without the picture effects.");
    Check(!game.Preparation(gameFolder, "1.0.2", rtx: false, 1).Any(s => s.Arguments.Contains("nvidia")), "NVIDIA's files for another card.");

    // The first start in a console mode copies the other one's saves, and never again.
    Put(At("data", "7952987A", "saves", "SARC1", "slot"), "x");
    Check(game.CopySavesOfOtherConsole("s") && File.ReadAllText(At("data-series-s", "7952987A", "saves", "SARC1", "slot")) == "x", "The saves were not copied.");
    Put(At("data-series-s", "7952987A", "saves", "SARC1", "slot"), "s");
    Check(!game.CopySavesOfOtherConsole("s") && !game.CopySavesOfOtherConsole("x"), "Saves were copied over others.");
    Check(File.ReadAllText(At("data", "7952987A", "saves", "SARC1", "slot")) == "x", "The other console's saves changed.");

    // What the game is told.
    Put(At("bin", "dlss", "nvngx_dlssd.dll"));
    var env = game.GameEnvironment(gameFolder);
    Check(env["LARP_CONSOLE"] == "series-s" && env["LARP_DATA_DIR"] == At("data-series-s") && env["LARP_DLSS_PRESET"] == "M" && env["LARP_RR"] == "on"
        && env["LARP_OWNED"] == "9PN4LLBR8RCH" && !env.ContainsKey("LARP_NO_MODS") && !env.ContainsKey("LARP_D3D12_BG_MODE") && !env.ContainsKey("LARP_DLSS_RR_PRESET"), "The game is told something else.");
    // (quietDriver is an entry of Anachronic 1.0.1 and 1.0.2. The game could freeze with it, so it counts no more.)
    game.Set(("console", "x"), ("mods", "false"), ("rays", "false"), ("quietDriver", "true"));
    env = game.GameEnvironment(gameFolder);
    Check(!env.ContainsKey("LARP_CONSOLE") && env["LARP_DATA_DIR"] == At("data") && env["LARP_NO_MODS"] == "1" && env["LARP_RR"] == "off" && !env.ContainsKey("LARP_D3D12_BG_MODE"), "The choices do not reach the game.");

    // The game: it is followed when it starts itself anew, and Stop ends it.
    File.Copy(Environment.ProcessPath!, game.Program, overwrite: true);
    game.Set(("console", "s"));
    Environment.SetEnvironmentVariable("LARP_CHECK_INHERITED", "yes");
    Put(At("again")); Put(At("logs", "play.log"), "earlier");
    var code = await game.PlayAsync(gameFolder, Log, default);
    calls = Calls();
    Check(code == 7 && calls.Count(c => c.StartsWith("larp")) == 2, $"The second start was not followed (code {code}).");
    Check(calls[0] == "larp -skipToIIS" && calls[1] == "console series-s, inherited ", "The game was started otherwise: " + calls[0] + ", " + calls[1]);
    Check(File.ReadAllText(At("logs", "play-1.log")) == "earlier" && File.ReadAllText(At("logs", "play.log")).Contains("hello") && log.Any(l => l.Contains("hello")), "The log is not complete.");
    Put(At("stay"));
    using var stop = new CancellationTokenSource();
    var running = game.PlayAsync(gameFolder, Log, stop.Token);
    while (!File.Exists(At("calls.txt"))) await Task.Delay(50);
    Check(AnachronicPackage.IsRunningFrom(root.FullName), "The running game was not seen.");
    stop.Cancel();
    try { await running; throw new Exception("Stop did not stop."); } catch (OperationCanceledException) { }
    for (var i = 0; i < 50 && AnachronicPackage.IsRunningFrom(root.FullName); i++) await Task.Delay(100);
    Check(!AnachronicPackage.IsRunningFrom(root.FullName), "Stop left the game running.");
    Console.WriteLine("Anachronic choices, preparation, saves, start, second start and stop passed.");
    return 0;
}
finally
{
    for (var i = 0; ; i++)
        try { root.Delete(recursive: true); break; }
        catch (Exception ex) when (i < 20 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
}
