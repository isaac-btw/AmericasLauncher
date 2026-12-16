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
    var argsLine = BogdyBuild.PlayArguments(Path.Combine(source, "PLAY_AMD.ps1"), exe, Path.Combine(game, "game_scarlett_master.exe"));
    Check(argsLine.Contains($"-Executable \"{exe}\"") && argsLine.Contains($"-GameDirectory \"{Path.Combine(game, ".")}\""),
        "Play script does not receive both paths");
    // v2.4.0's PLAY_AMD.ps1 fetches D3D12\D3D12Core.dll and the other files beside the source root, but the exe runs
    // from build\artifacts\<build> and loads .\D3D12\ relative to itself: they must go beside the exe.
    var depsLine = BogdyBuild.DepsArguments(Path.Combine(source, "scripts", "CHECK_DEPS_AMD.ps1"), exe);
    Check(depsLine.Contains($"-Root \"{Path.Combine(first, ".")}\"") && depsLine.Contains("-File \""),
        "Dependency check does not target the exe's folder: " + depsLine);
    Console.WriteLine("Bogdy build checks passed.");
}
finally
{
    root.Delete(recursive: true);
}
