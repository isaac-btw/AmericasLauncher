// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace AmericasLauncher.Services;

/// <summary>
/// Linux: the Windows runners (.exe) run through umu-run (Proton) in the launcher's own prefix.
/// Every member is a no-op on Windows.
/// </summary>
public static class Proton
{
    private const string UmuRepo = "Open-Wine-Components/umu-launcher";
    private static readonly SemaphoreSlim UmuLock = new(1, 1);

    private static string UmuDir => Path.Combine(Paths.Root, "tools", "umu");
    private static string BundledUmu => Path.Combine(UmuDir, "umu", "umu-run");

    /// <summary>umu-run from PATH, else the copy the launcher downloaded, else null.</summary>
    public static string? UmuRun => Tools.Find("umu-run") ?? (File.Exists(BundledUmu) ? BundledUmu : null);

    /// <summary>Downloads the umu-launcher zipapp when no umu-run is installed. Returns false if that failed.</summary>
    public static async Task<bool> EnsureUmuAsync(Action<string> log, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsLinux() || UmuRun != null) return true;
        await UmuLock.WaitAsync(ct);
        try
        {
            if (UmuRun != null) return true;
            if (Tools.Find("python3") == null)
            {
                log("[!!] umu-run (runs Windows programs with Proton) needs python3. Install python3 or umu-launcher with your package manager.");
                return false;
            }
            log("[..] Downloading umu-launcher (runs the runners with Proton)...");
            using var http = Tools.Http();
            var release = await http.GetStringAsync($"https://api.github.com/repos/{UmuRepo}/releases/latest", ct);
            var url = JsonDocument.Parse(release).RootElement.GetProperty("assets").EnumerateArray()
                .Select(a => a.GetProperty("browser_download_url").GetString())
                .FirstOrDefault(u => u != null && u.EndsWith("-zipapp.tar", StringComparison.Ordinal))
                ?? throw new InvalidOperationException("The umu-launcher release has no zipapp.");
            var tmp = UmuDir + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            await using (var tar = await http.GetStreamAsync(url, ct))
                await TarFile.ExtractToDirectoryAsync(tar, tmp, overwriteFiles: true, ct);
            if (Directory.Exists(UmuDir)) Directory.Delete(UmuDir, true);
            Directory.Move(tmp, UmuDir);
            log("[ok] umu-launcher downloaded. The first start also downloads Proton (about 1 GB), so it takes a while.");
            return UmuRun != null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log("[!!] Could not download umu-launcher: " + ex.Message);
            return false;
        }
        finally { UmuLock.Release(); }
    }

    /// <summary>The path as a Windows program in the prefix sees it (Z: is the Linux root).</summary>
    public static string WinPath(string path) =>
        OperatingSystem.IsLinux() && Path.IsPathRooted(path) ? "Z:" + Path.GetFullPath(path).Replace('/', '\\') : path;

    /// <summary>
    /// Rewrites a start of a .exe into a start through umu-run (Linux only; anything else is returned unchanged).
    /// Shell-execute is turned off, since the .exe is run, not opened.
    /// </summary>
    public static ProcessStartInfo Wrap(ProcessStartInfo psi)
    {
        if (!OperatingSystem.IsLinux() || !psi.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return psi;
        var umu = UmuRun;
        if (umu == null)
        {
            EnsureUmuAsync(_ => { }).GetAwaiter().GetResult();
            umu = UmuRun ?? throw new InvalidOperationException(
                "umu-run was not found and could not be downloaded. Install umu-launcher (and python3) with your package manager.");
        }

        var args = new List<string> { psi.FileName };
        args.AddRange(psi.ArgumentList.Count > 0 ? psi.ArgumentList : SplitArgs(psi.Arguments));
        psi.UseShellExecute = false;
        psi.FileName = umu;
        psi.Arguments = "";
        psi.ArgumentList.Clear();
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (string.IsNullOrEmpty(psi.WorkingDirectory)) psi.WorkingDirectory = Path.GetDirectoryName(args[0]);

        Directory.CreateDirectory(Paths.Prefix);
        var env = psi.Environment;
        env["WINEPREFIX"] = Paths.Prefix;
        env.TryAdd("GAMEID", "umu-default");
        env.TryAdd("STORE", "none");
        // Known fixes for these runners on NVIDIA (GPU hangs and faults in vkd3d-proton) and DLSS.
        if (HasNvidia)
        {
            env.TryAdd("PROTON_ENABLE_NVAPI", "1");
            env.TryAdd("VKD3D_DISABLE_EXTENSIONS", "VK_NV_raw_access_chains");
            env.TryAdd("VKD3D_CONFIG", "no_descriptor_heap");
        }
        // Without hidraw, DualShock 4 / DualSense pads show up as XInput pads (Valve's list, as in Proton's own script).
        env.TryAdd("PROTON_DISABLE_HIDRAW", "0x054C/0x05C4,0x054C/0x09CC,0x054C/0x0BA0,0x054C/0x0CE6,0x054C/0x0DF2");
        return psi;
    }

    private static bool HasNvidia => Directory.Exists("/proc/driver/nvidia");

    /// <summary>Linux: running Windows processes started from <paramref name="exePath"/>. The caller disposes them.</summary>
    public static List<Process> FindExeProcesses(string exePath)
    {
        var win = WinPath(exePath);
        var found = new List<Process>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                var first = File.ReadAllText($"/proc/{proc.Id}/cmdline").Split('\0')[0];
                if (string.Equals(first, win, StringComparison.OrdinalIgnoreCase) || first == exePath)
                {
                    found.Add(proc);
                    continue;
                }
            }
            catch { /* exited, or not ours */ }
            proc.Dispose();
        }
        return found;
    }

    /// <summary>Splits a Windows command line into arguments (CommandLineToArgvW rules).</summary>
    public static List<string> SplitArgs(string commandLine)
    {
        var args = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (c == '\\')
            {
                var n = 0;
                while (i < commandLine.Length && commandLine[i] == '\\') { n++; i++; }
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    sb.Append('\\', n / 2);
                    if (n % 2 == 1) sb.Append('"'); else { quoted = !quoted; any = true; }
                }
                else { sb.Append('\\', n); i--; }
            }
            else if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (sb.Length > 0 || any) args.Add(sb.ToString());
                sb.Clear();
                any = false;
            }
            else sb.Append(c);
        }
        if (sb.Length > 0 || any) args.Add(sb.ToString());
        return args;
    }
}
