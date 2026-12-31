// SPDX-License-Identifier: GPL-2.0-only
using System.IO.Compression;
using AmericasLauncher.Services;

var root = Directory.CreateTempSubdirectory("anachronic-package-test-");
try
{
    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
    static void Reject(Action action, string what)
    {
        try { action(); }
        catch (IOException) { return; }
        throw new Exception(what);
    }
    string MakeZip(string version)
    {
        var path = Path.Combine(root.FullName, version + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var name in new[] { "Anachronic.exe", "bin/hustler.exe" })
        {
            using var writer = new StreamWriter(zip.CreateEntry($"Anachronic-{version}/{name}").Open());
            writer.Write(version);
        }
        return path;
    }

    Check(AnachronicPackage.IsProgramZip("Anachronic-1.0.1.zip", "v1.0.1"), "The program zip was not recognized.");
    foreach (var other in new[] { "Anachronic-1.0.1-source.zip", "SHA256SUMS.txt", "Anachronic-1.0.0-UPDATE.zip", "Anachronic-1.0.1-rc.1.zip" })
        Check(!AnachronicPackage.IsProgramZip(other, "v1.0.1"), other + " was taken for the program zip.");

    // An update replaces the program and leaves everything the player has.
    var target = Path.Combine(root.FullName, "anachronic");
    AnachronicPackage.Install(MakeZip("1.0.1"), target);
    string[] own = ["data-series-s/7952987A/saves/slot", "data/7952987A/settings.ini", "mods/mine.asi", "cache/shaders.bin", "launcher.json"];
    foreach (var name in own)
    {
        var path = Path.Combine(target, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
    }
    AnachronicPackage.Install(MakeZip("1.0.2"), target);
    void Intact(string folder)
    {
        Check(File.ReadAllText(Path.Combine(folder, "Anachronic.exe")) == "1.0.2", "The launcher was not updated.");
        Check(File.ReadAllText(Path.Combine(folder, "bin", "hustler.exe")) == "1.0.2", "The game was not updated.");
        foreach (var name in own) Check(File.ReadAllText(Path.Combine(folder, name)) == name, name + " was changed.");
    }
    Intact(target);

    // A move takes the player's files along, and a move that fails leaves everything where it was.
    var moved = Path.Combine(root.FullName, "moved");
    AnachronicPackage.Move(target, moved);
    Intact(moved);
    var occupied = Directory.CreateDirectory(Path.Combine(root.FullName, "occupied")).FullName;
    File.WriteAllText(Path.Combine(occupied, "other.txt"), "other");
    Reject(() => AnachronicPackage.Move(moved, occupied), "Moved into a folder with other files.");
    Reject(() => AnachronicPackage.Move(moved, Path.Combine(moved, "inside")), "Moved a folder into itself.");
    using (File.Open(Path.Combine(moved, "launcher.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        Reject(() => AnachronicPackage.Move(moved, Path.Combine(root.FullName, "locked")), "Moved a locked file.");
    Intact(moved);

    Check(!AnachronicPackage.IsRunningFrom(moved), "Nothing runs from the test folder.");
    Console.WriteLine("Anachronic zip choice, update with player files, move and failed move passed.");
}
finally { root.Delete(recursive: true); }
