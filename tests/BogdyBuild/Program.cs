using AmericasLauncher.Services;

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

var root = Directory.CreateTempSubdirectory("Bogdy build ");
try
{
    var source = root.CreateSubdirectory("José (test)").FullName;
    var builds = Directory.CreateDirectory(Path.Combine(source, "build", "artifacts"));
    var first = builds.CreateSubdirectory("154884cd-generic-20261211-234312").FullName;
    var second = builds.CreateSubdirectory("154884c-20261212-000001").FullName;
    var outside = root.CreateSubdirectory("other").FullName;
    foreach (var dir in new[] { first, second, outside })
        File.WriteAllText(Path.Combine(dir, "victory-amd.exe"), "fixture");

    foreach (var (prefix, folder) in new[] { ("BUILT=", first), ("APPLICATION_BUILD=", second) })
    {
        var output = BogdyBuild.OutputDirectory(prefix + folder);
        var marker = BogdyBuild.RelativeExe(source, output);
        Check(marker == Path.GetRelativePath(source, Path.Combine(folder, "victory-amd.exe")), "Wrong build selected");
        Check(File.Exists(Path.Combine(source, marker!)), "Relative marker did not resolve");
    }
    Check(BogdyBuild.OutputDirectory("SHA256=123") == null, "Unrelated log line accepted");
    Check(BogdyBuild.RelativeExe(source, null) == null, "A previous build was reused");
    Check(BogdyBuild.RelativeExe(source, outside) == null, "Outside directory accepted");
    Check(BogdyBuild.RelativeExe(source, Path.Combine(first, "..", "missing")) == null, "Missing output accepted");
    Check(BogdyBuild.RelativeExe(source, "build/artifacts/current") == null, "Relative output accepted");
    Check(BogdyBuild.RelativeExe(source, first + "\0") == null, "Invalid output accepted");
    var exe = Path.Combine(first, "victory-amd.exe");
    var game = Path.Combine(source, "Game Folder");
    var script = Path.Combine(source, "PLAY_AMD.ps1");
    var gameExe = Path.Combine(game, "game_scarlett_master.exe");
    var cache = Path.Combine(source, "shader cache é");
    var argsLine = BogdyBuild.PlayArguments(script, exe, gameExe);
    Check(argsLine.Contains($"-Executable \"{exe}\"") && argsLine.Contains($"-GameDirectory \"{Path.Combine(game, ".")}\""),
        "Play script does not receive both paths");
    Check(!BogdyBuild.PlayCache(script).Selectable, "Missing script offered an override");
    File.WriteAllText(script, """
        [CmdletBinding()]
        # VIctory Bogdy AMD beta23
        param([string]$GameDirectory, [string]$Executable, [string]$LogDirectory,
            # Test runs: other data and cache folders.
            [string]$DataDirectory, [string]$CacheDirectory,
            [ValidateSet('series-x','series-s')][string]$Console='series-x',
            [ValidateRange(0,8192)][Nullable[int]]$TextureTargetReserveMB)
        $env:BOGDY_CACHE_DIR = $cache
        """);
    Check(BogdyBuild.PlayCache(script) == ("bogdy-cache", true), "Current play script not recognized");
    Check(BogdyBuild.PlayArguments(script, exe, gameExe, cache + Path.DirectorySeparatorChar) ==
        argsLine + $" -CacheDirectory \"{cache}\"", "Custom path changed other launch arguments");
    Check(BogdyBuild.PlayArguments(script, exe, gameExe, "") == argsLine, "Reset still overrides the script");
    foreach (var header in new[]
    {
        "param([string]$GameDirectory, [string]$Executable)",
        "# param([string]$CacheDirectory)\nparam($GameDirectory)",
        "param($GameDirectory, <# [string]$CacheDirectory, #> $Executable)",
        "param($Value = 'x, [string]$CacheDirectory, y')",
        "param($CacheDirectoryOld, $Other=$CacheDirectory)",
        "function Test { param([string]$CacheDirectory) }"
    })
    {
        File.WriteAllText(script, header + "\n$env:VICTORY_CACHE_DIR = Join-Path $privateRoot 'cache'\n");
        Check(BogdyBuild.PlayCache(script) == ("cache", false), "Unrelated text counted as a parameter: " + header);
        Check(BogdyBuild.PlayArguments(script, exe, gameExe, cache) == argsLine, "Legacy script received an unsupported argument");
    }
    Console.WriteLine("Bogdy build and launch checks passed.");
}
finally
{
    root.Delete(recursive: true);
}
