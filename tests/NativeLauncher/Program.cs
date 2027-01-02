// SPDX-License-Identifier: GPL-2.0-only
// Catches a button that opens an unrelated program from a game folder, and a missing button for
// runners whose launcher is named differently or sits above the engine. No other check covers this lookup.
using AmericasLauncher.Services;

var temp = Directory.CreateTempSubdirectory("native-launcher-");
try
{
    string Put(params string[] parts)
    {
        var path = Path.Combine([temp.FullName, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }
    void Check(string name, string id, string? exe, string? expected)
    {
        var found = NativeLauncher.Find(id, exe);
        if (!string.Equals(found, expected, StringComparison.OrdinalIgnoreCase))
            throw new Exception($"{name}: expected {expected ?? "none"}, got {found ?? "none"}");
        Console.WriteLine("PASS " + name);
    }

    var tequila = Put("tequila", "tequila.exe");
    Check("runner without a launcher", "tequila", tequila, null);
    Check("launcher appears after an update", "tequila", tequila, Put("tequila", "tequila-launcher.exe"));
    var continued = Put("continued", "vodka-continued.exe");
    Put("continued", "vodka-launcher.exe");
    Check("another runner's launcher is ignored", "vodka-continued", continued, null);

    var custom = Put("game", "custom.exe");
    Put("game", "Launcher.exe");
    Put("game", "AmericasLauncher.exe");
    Check("unrelated launchers in a game folder are ignored", "custom", custom, null);
    Check("custom runner", "custom", custom, Put("game", "custom-launcher.exe"));

    var engine = Put("coroq", "native", "coroq-engine.exe");
    Check("Coroq without its launcher", "coroq", engine, null);
    Check("Coroq launcher above the engine", "coroq", engine, Put("coroq", "Coroq.exe"));
    var wingvin = Put("wingvin", "WingVIn.exe");
    Check("WingVIn is its own launcher", "wingvin", wingvin, wingvin);

    Put("gone", "vodka-launcher.exe");
    Check("launcher left behind without its runner", "vodka", Path.Combine(temp.FullName, "gone", "vodka.exe"), null);
    Check("no executable path", "vodka", "", null);
}
finally { temp.Delete(true); }
