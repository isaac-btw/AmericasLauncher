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
    var depsArgs = BogdyBuild.CheckDepsArguments(Path.Combine(source, "CHECK_DEPS_AMD.ps1"), first);
    Check(depsArgs.Contains($"-Root \"{first}\""), "Deps script does not receive artifact folder");
    Directory.CreateDirectory(Path.Combine(first, "D3D12"));
    File.WriteAllText(Path.Combine(first, "D3D12", "D3D12Core.dll"), "agility");
    File.WriteAllText(Path.Combine(source, "SDL3.dll"), "sdl3");
    BogdyBuild.MirrorLaunchFiles(source, exe);
    Check(File.Exists(Path.Combine(source, "victory-amd.exe")), "victory-amd.exe not staged to source root");
    Check(File.Exists(Path.Combine(source, "D3D12", "D3D12Core.dll")), "D3D12Core.dll not mirrored to source root");
    Check(File.Exists(Path.Combine(first, "SDL3.dll")), "SDL3.dll not mirrored to artifact folder");
    Console.WriteLine("Bogdy build checks passed.");
}
finally
{
    root.Delete(recursive: true);
}
