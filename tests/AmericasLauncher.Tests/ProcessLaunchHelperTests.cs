// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using AmericasLauncher.Services;
using Xunit;

namespace AmericasLauncher.Tests;

public sealed class ProcessLaunchHelperTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "al-proc-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void FormatLaunchArguments_Preserves_Special_Chars_And_Paths()
    {
        var folder = @"D:\Games & Tests\GTA6 (100%)\Build\";
        var exe = @"D:\Games & Tests\GTA6 (100%)\Build\game_scarlett_master.exe";
        var formatted = ProcessLaunchHelper.FormatLaunchArguments("run \"{gameExe}\" --execute", folder, exe, "--rt");

        Assert.Equal("run \"D:\\Games & Tests\\GTA6 (100%)\\Build\\game_scarlett_master.exe\" --execute --rt", formatted);
    }

    [Fact]
    public void FormatLaunchArguments_Fills_Placeholders_In_Extra_Arguments()
    {
        var formatted = ProcessLaunchHelper.FormatLaunchArguments(
            "run", @"D:\Game\", @"D:\Game\game.exe", "--root \"{gameFolder}\" --exe \"{gameExe}\"");

        Assert.Equal("run --root \"D:\\Game\" --exe \"D:\\Game\\game.exe\"", formatted);
    }

    [Fact]
    public void IsCnfScriptPauseLine_Ignores_Game_Prompts_And_Matches_Pause_Or_Exit()
    {
        Assert.True(ProcessLaunchHelper.IsCnfScriptPauseLine("exit 0"));
        Assert.True(ProcessLaunchHelper.IsCnfScriptPauseLine("EXIT -1"));
        Assert.True(ProcessLaunchHelper.IsCnfScriptPauseLine("Press any key to continue . . ."));
        Assert.False(ProcessLaunchHelper.IsCnfScriptPauseLine("[INFO] UI: Press any key to start game"));
    }

    [Fact]
    public void BuildSafeCmdInvocation_Uses_AutoRun_Guard_And_Double_Quotes()
    {
        var cmd = ProcessLaunchHelper.BuildSafeCmdInvocation(@"C:\Games & More\series-x.cmd");
        Assert.StartsWith("/d /c \"\"", cmd);
        Assert.Contains("series-x.cmd", cmd);
    }

    [Fact]
    public void StartWithOutputToFile_Keeps_Writing_After_The_Launcher_Lets_Go()
    {
        Directory.CreateDirectory(_tempDir);
        var log = Path.Combine(_tempDir, "game log.txt");
        File.WriteAllText(log, "earlier" + Environment.NewLine);
        var process = StartCmd("/d /c ping -n 2 127.0.0.1 >nul & echo to-stdout& echo to-stderr 1>&2", log);
        using var game = Process.GetProcessById(process.Id);

        process.Dispose();   // all the launcher holds is gone, as after closing it
        Assert.True(game.WaitForExit(15000));

        var text = File.ReadAllText(log);
        Assert.Contains("earlier", text);
        Assert.Contains("to-stdout", text);
        Assert.Contains("to-stderr", text);
    }

    [Fact]
    public void StartWithOutputToFile_Still_Takes_Input()
    {
        Directory.CreateDirectory(_tempDir);
        var log = Path.Combine(_tempDir, "game.log");
        using var process = StartCmd("/d /c findstr \"^\"", log);

        process.StandardInput.WriteLine("typed-in-the-launcher");
        process.StandardInput.Close();
        Assert.True(process.WaitForExit(15000));

        Assert.Contains("typed-in-the-launcher", File.ReadAllText(log));
    }

    private static Process StartCmd(string arguments, string log)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            }
        };
        Assert.True(ProcessLaunchHelper.StartWithOutputToFile(process, log));
        return process;
    }

    [Fact]
    public void IsRunningOrUnreadable_Treats_Access_Denied_As_Running()
    {
        const int accessDenied = 5;
        Assert.True(ProcessLaunchHelper.IsRunningOrUnreadable(() => throw new Win32Exception(accessDenied)));
        Assert.True(ProcessLaunchHelper.IsRunningOrUnreadable(() => throw new UnauthorizedAccessException()));
        Assert.False(ProcessLaunchHelper.IsRunningOrUnreadable(() => throw new InvalidOperationException()));   // it exited
        Assert.False(ProcessLaunchHelper.IsRunningOrUnreadable(() => false));   // some other exe
        Assert.True(ProcessLaunchHelper.IsRunningOrUnreadable(() => true));
    }

    [Fact]
    public void CreateTempFilePath_Generates_Unique_Paths()
    {
        var a = ProcessLaunchHelper.CreateTempFilePath("al-test", ".cmd");
        var b = ProcessLaunchHelper.CreateTempFilePath("al-test", ".cmd");
        Assert.NotEqual(a, b);
        Assert.EndsWith(".cmd", a);
    }

    [Fact]
    public async Task ExtractZipSafeAsync_Respects_KeepFilter_And_Blocks_ZipSlip()
    {
        Directory.CreateDirectory(_tempDir);
        var okZip = Path.Combine(_tempDir, "ok.zip");
        using (var arc = ZipFile.Open(okZip, ZipArchiveMode.Create))
        {
            var e1 = arc.CreateEntry("bin/larp.exe");
            using (var w = new StreamWriter(e1.Open())) w.Write("new-exe");
            var e2 = arc.CreateEntry("data/save.dat");
            using (var w = new StreamWriter(e2.Open())) w.Write("new-save");
        }

        var dest = Path.Combine(_tempDir, "out");
        Directory.CreateDirectory(Path.Combine(dest, "data"));
        File.WriteAllText(Path.Combine(dest, "data", "save.dat"), "existing-save");

        var extracted = await ProcessLaunchHelper.ExtractZipSafeAsync(
            okZip, dest, skipIfExists: rel => rel.StartsWith("data/", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(1, extracted);
        Assert.Equal("new-exe", File.ReadAllText(Path.Combine(dest, "bin", "larp.exe")));
        Assert.Equal("existing-save", File.ReadAllText(Path.Combine(dest, "data", "save.dat")));

        var evilZip = Path.Combine(_tempDir, "evil.zip");
        using (var arc = ZipFile.Open(evilZip, ZipArchiveMode.Create))
        {
            var evil = arc.CreateEntry("../../escape.txt");
            using var w = new StreamWriter(evil.Open());
            w.Write("pwn");
        }

        await Assert.ThrowsAsync<InvalidDataException>(
            () => ProcessLaunchHelper.ExtractZipSafeAsync(evilZip, Path.Combine(_tempDir, "dest2")));
    }
}
