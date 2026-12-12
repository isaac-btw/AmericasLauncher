// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
}
static void Write(string root, string path)
{
    var file = Path.Combine(root, path);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, path);
}
static bool Exists(string root, string path) => File.Exists(Path.Combine(root, path));
static bool Refuses(Action action)
{
    try { action(); return false; }
    catch (IOException) { return true; }
}

var tmp = Directory.CreateTempSubdirectory("americas-uninstall-test-").FullName;
try
{
    var managed = Path.Combine(tmp, "source");
    var other = Path.Combine(tmp, "other");
    foreach (var name in new[] { "runner.exe", "bin/support.dll", "DaTa/title/progress.sav",
                                 "bin/mods/custom.zip", "options.ini", "last-choice.txt" })
        Write(managed, name);
    Write(other, "second-runner.exe");
    File.SetAttributes(Path.Combine(managed, "bin", "support.dll"), FileAttributes.ReadOnly);
    RunnerUninstall.RemoveManagedInstall(managed);
    Check(!Exists(managed, "runner.exe") && !Exists(managed, "bin/support.dll"), "Managed install files removed");
    Check(Exists(managed, "DaTa/title/progress.sav") && Exists(managed, "bin/mods/custom.zip"), "Nested saves and mods preserved");
    Check(Exists(managed, "options.ini") && Exists(managed, "last-choice.txt"), "Known settings files preserved");
    Check(Exists(other, "second-runner.exe"), "Sibling installation untouched");

    var shared = Path.Combine(tmp, "shared");
    foreach (var file in new[] { "darner.exe", "game_scarlett_master.exe", "unrelated.dat", "data/title/game.sav" })
        Write(shared, file);
    RunnerUninstall.RemoveEntryPoints(shared, ["darner.exe"]);
    Check(!Exists(shared, "darner.exe") && Exists(shared, "game_scarlett_master.exe") &&
          Exists(shared, "unrelated.dat") && Exists(shared, "data/title/game.sav"), "Shared install removes only the runner executable");
    Check(Refuses(() => RunnerUninstall.RemoveManagedInstall(shared, shared)) &&
          Exists(shared, "game_scarlett_master.exe"), "Overlapping game root refused without deleting anything");

    Write(managed, "check.exe");
    Check(Refuses(() => RunnerUninstall.RemoveEntryPoints(managed, ["check.exe", "../other/second-runner.exe"])) &&
          Exists(managed, "check.exe") && Exists(other, "second-runner.exe"), "Out-of-folder entry point refused before deleting files");
    Check(RunnerUninstall.ManagedChild(tmp, "..") is null &&
          RunnerUninstall.ManagedChild(tmp, "other") == other, "Only direct managed children accepted");

    if (!OperatingSystem.IsWindows()) // Windows symlink creation may require Developer Mode.
    {
        var link = Path.Combine(managed, "external");
        Directory.CreateSymbolicLink(link, other);
        try
        {
            Check(Refuses(() => RunnerUninstall.RemoveManagedInstall(managed)) &&
                  Exists(managed, "check.exe") && Exists(other, "second-runner.exe"), "Link refused without affecting either folder");
        }
        finally { Directory.Delete(link); }
    }
}
finally { Directory.Delete(tmp, recursive: true); }
