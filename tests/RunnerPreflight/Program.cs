// SPDX-License-Identifier: GPL-2.0-only
using System.Security.AccessControl;
using System.Security.Principal;
using AmericasLauncher.Services;

var root = Directory.CreateTempSubdirectory("launcher-preflight-");
try
{
    var runnerDir = Path.Combine(root.FullName, "vodka");
    var runner = Path.Combine(runnerDir, "vodka.exe");
    const string marker = @"D3D12\D3D12Core.dll";
    var game = Path.Combine(root.FullName, "Game");
    var exe = Path.Combine(game, "game_scarlett_master.exe");
    var saves = Path.Combine(root.FullName, "larp", "data");

    IReadOnlyList<PreflightItem> Check(string? saveFolder = null, string? folder = null, string? gameExe = null) =>
        RunnerPreflight.Check("Vodka", runner, marker, folder ?? game, gameExe ?? exe, saveFolder ?? saves);

    PreflightItem Item(IReadOnlyList<PreflightItem> items, string name) =>
        items.Single(i => i.Name == name);

    void Expect(bool condition, string what)
    {
        if (!condition) throw new Exception(what);
    }

    // Nothing installed or selected: every missing item names its path and a next step; a save folder that a first run
    // would create is fine.
    var empty = RunnerPreflight.Check("Vodka", runner, marker, "", "", saves);
    Expect(Item(empty, "Vodka") is { Ok: false, Fix: { } f1 } && f1.Contains("'Install'") && Item(empty, "Vodka").Path == runner, "missing runner");
    Expect(!Item(empty, "Direct3D 12 Agility SDK").Ok && Item(empty, "Direct3D 12 Agility SDK").Path == Path.Combine(runnerDir, marker), "missing D3D12");
    Expect(Item(empty, "Game Folder") is { Ok: false, Path: RunnerPreflight.NotSelected }, "unselected folder");
    Expect(!Item(empty, "Game Exe").Ok, "unselected exe");
    Expect(empty.All(i => i.Name != "Game data"), "game data is only checked for a valid exe");
    Expect(Item(empty, "Save folder").Ok, "a save folder under a writable folder is fine before the first run");
    Expect(!Directory.Exists(Path.Combine(root.FullName, "larp")), "the check must not create the save folder");

    // A runner without the Agility SDK requirement has no D3D12 line.
    Expect(RunnerPreflight.Check("Other", runner, null, game, exe, saves).All(i => i.Name != "Direct3D 12 Agility SDK"), "no D3D12 line");

    Directory.CreateDirectory(Path.Combine(runnerDir, "D3D12"));
    File.WriteAllText(runner, "inert");
    File.WriteAllText(Path.Combine(runnerDir, marker), "inert");
    Directory.CreateDirectory(game);
    File.WriteAllText(exe, "inert");

    var noData = Check();
    Expect(Item(noData, "Vodka").Ok && Item(noData, "Direct3D 12 Agility SDK").Ok, "installed runner");
    Expect(Item(noData, "Game Folder").Ok && Item(noData, "Game Exe").Ok, "valid game paths");
    Expect(Item(noData, "Game data") is { Ok: false } d && d.Path == Path.Combine(game, "data"), "missing data folder");

    Directory.CreateDirectory(Path.Combine(game, "data"));
    Expect(Item(Check(), "Game data") is { Ok: false } t && t.Path.EndsWith("ttdb_graphics.ttpf", StringComparison.Ordinal), "missing texture");
    Directory.CreateDirectory(Path.Combine(game, "data", "ttdb", "graphics"));
    File.WriteAllText(Path.Combine(game, "data", "ttdb", "graphics", "ttdb_graphics.ttpf"), "inert");
    Expect(Check().All(i => i.Ok), "a complete setup has no problem: " + string.Join("; ", Check().Where(i => !i.Ok).Select(i => i.Name)));

    // Vodka Continued with its native renderer on: Play starts native\vodka-native.exe, so that file counts too.
    var native = Path.Combine(runnerDir, "native", "vodka-native.exe");
    PreflightItem Native(string? refusal = null) =>
        Item(RunnerPreflight.Check("Vodka Continued", runner, marker, game, exe, saves, native, refusal), "Native PC renderer");
    Expect(Check().All(i => i.Name != "Native PC renderer"), "no native line while it is off");
    Expect(Native() is { Ok: false } n && n.Path == native, "missing native renderer");
    Directory.CreateDirectory(Path.GetDirectoryName(native)!);
    File.WriteAllText(native, "inert");
    Expect(Native().Ok, "installed native renderer");
    Expect(Native("Not on this card.").Fix?.StartsWith("Not on this card.", StringComparison.Ordinal) == true, "native renderer refused on this PC");

    // The runner picked as the game, or an exe outside the game folder.
    var asGame = Check(gameExe: runner);
    Expect(Item(asGame, "Game Exe").Fix == GamePaths.ChooseGameExe, "an exe outside the game folder");
    File.Copy(runner, Path.Combine(game, "vodka.exe"));
    Expect(Item(Check(gameExe: Path.Combine(game, "vodka.exe")), "Game Exe").Fix == GamePaths.RunnerAsGame, "runner as game");

    // Save folders: unknown, relative, blocked by a file, and denied by permissions.
    Expect(Item(RunnerPreflight.Check("Vodka", runner, marker, game, exe, null), "Save folder") is { Ok: false, Path: "LARP_DATA_DIR" }, "unknown data folder");
    Expect(!Item(Check(saveFolder: @"larp\data"), "Save folder").Ok, "relative data folder");
    var blocker = Path.Combine(root.FullName, "blocked");
    File.WriteAllText(blocker, "inert");
    Expect(Item(Check(saveFolder: Path.Combine(blocker, "data")), "Save folder") is { Ok: false, Fix: { } f2 } && f2.Contains(blocker), "file in the way");

    var locked = Directory.CreateDirectory(Path.Combine(root.FullName, "locked"));
    Expect(RunnerPreflight.CanWriteFolder(locked.FullName), "a temp folder takes new files");
    var user = WindowsIdentity.GetCurrent().User!;
    var deny = new FileSystemAccessRule(user, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
    var security = locked.GetAccessControl();
    security.AddAccessRule(deny);
    locked.SetAccessControl(security);
    try
    {
        Expect(!RunnerPreflight.CanWriteFolder(locked.FullName), "a denied folder must be reported");
        Expect(Item(Check(saveFolder: Path.Combine(locked.FullName, "data")), "Save folder") is { Ok: false, Fix: { } f3 } && f3.Contains(locked.FullName), "denied save folder");
        Expect(!Directory.EnumerateFileSystemEntries(locked.FullName).Any(), "the check must not write into the folder");
    }
    finally
    {
        security.RemoveAccessRule(deny);
        locked.SetAccessControl(security);
    }

    Console.WriteLine("Runner preflight checks passed.");
}
finally
{
    root.Delete(recursive: true);
}
