// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// CNF's automatic NVIDIA shader heap button: detects NVIDIA VRAM via DXGI and runs
/// "larp.exe nv-profile --mb 2048" for 16 GB+ VRAM or "--mb 1024" otherwise.
/// </summary>
public partial class MainWindow
{
    [DllImport("shell32.dll")]
    private static extern bool IsUserAnAdmin();

    private static bool IsProcessElevated()
    {
        try { return IsUserAnAdmin(); }
        catch { return false; }
    }

    private static string? CnfLarpExePath()
    {
        var inBin = Path.Combine(CnfFolderPath, "bin", "larp.exe");
        if (File.Exists(inBin)) return inBin;
        var inRoot = Path.Combine(CnfFolderPath, "larp.exe");
        return File.Exists(inRoot) ? inRoot : null;
    }

    private void UpdateCnfNvProfileState()
    {
        if (CnfNvProfileButton == null) return;
        CnfNvProfileButton.IsEnabled = CnfLarpExePath() != null && !_cnfBusy && !_cnfRunning;
    }

    private async void CnfNvProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_cnfBusy || _cnfRunning) return;

        var larpExe = CnfLarpExePath();
        if (larpExe == null)
        {
            LocBox.Show("larp.exe was not found in the CNF folder. Install CNF first.",
                "CNF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var gpu = GpuVramService.DetectNvidiaGpu();
        if (gpu == null)
        {
            CnfLog("No NVIDIA GPU was detected. larp.exe nv-profile only applies to NVIDIA GPUs.");
            LocBox.Show("No NVIDIA GPU was detected. This setting only applies to NVIDIA graphics cards.",
                "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var mb = gpu.RecommendedShaderHeapMb;
        _cnfBusy = true;
        _cnfNote = $"Applying NVIDIA shader heap ({mb} MB)...";
        UpdateCnfState();

        try
        {
            var workDir = Path.GetDirectoryName(larpExe) ?? CnfFolderPath;
            CnfLog($"Detected NVIDIA GPU: {gpu.Name} (~{gpu.ApproxVramGb} GB VRAM) -> using --mb {mb}.");

            // Read-only probe (no Administrator rights needed) so unsupported larp.exe builds fail cleanly before UAC.
            var probeLines = new ConcurrentQueue<string>();
            var probeCode = await ProcessRunner.RunInteractiveAsync(
                larpExe, "nv-profile", workDir,
                line => probeLines.Enqueue(line), _ => { }, CancellationToken.None, closeInput: true);
            if (probeCode != 0)
            {
                foreach (var line in probeLines) CnfLog(line);
                CnfLog("Your installed larp.exe does not appear to support nv-profile (or the NVIDIA driver is unavailable). Update CNF first.");
                _cnfNote = "NVIDIA shader heap failed: your installed larp.exe may not support nv-profile.";
                return;
            }

            CnfLog($"> larp.exe nv-profile --mb {mb}");
            if (IsProcessElevated())
            {
                var code = await ProcessRunner.RunInteractiveAsync(
                    larpExe, $"nv-profile --mb {mb}", workDir,
                    CnfLog, _ => { }, CancellationToken.None, closeInput: true);
                _cnfNote = code == 0
                    ? $"NVIDIA shader heap set to {mb} MB."
                    : $"Failed to set NVIDIA shader heap (exit code {code}).";
                return;
            }

            CnfLog("Requesting Administrator permission (UAC)...");
            Process? proc;
            try
            {
                proc = Process.Start(new ProcessStartInfo
                {
                    FileName = larpExe,
                    Arguments = $"nv-profile --mb {mb}",
                    WorkingDirectory = workDir,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                CnfLog("Administrator prompt was canceled.");
                _cnfNote = "NVIDIA shader heap update canceled.";
                return;
            }

            if (proc == null)
            {
                CnfLog("Could not start larp.exe as Administrator.");
                _cnfNote = "Failed to set NVIDIA shader heap (exit code -1).";
                return;
            }

            using (proc)
            {
                await proc.WaitForExitAsync();
                if (proc.ExitCode != 0)
                {
                    CnfLog($"larp.exe nv-profile --mb {mb} failed with exit code {proc.ExitCode}.");
                    _cnfNote = $"Failed to set NVIDIA shader heap (exit code {proc.ExitCode}).";
                    return;
                }
            }

            await ProcessRunner.RunInteractiveAsync(
                larpExe, "nv-profile", workDir,
                CnfLog, _ => { }, CancellationToken.None, closeInput: true);
            CnfLog($"NVIDIA shader heap set to {mb} MB.");
            _cnfNote = $"NVIDIA shader heap set to {mb} MB.";
        }
        catch (Exception ex)
        {
            CnfLog("ERROR: " + ex.Message);
            var code = ex is Win32Exception w ? w.NativeErrorCode : ex.HResult;
            _cnfNote = $"Failed to set NVIDIA shader heap (exit code {code}).";
        }
        finally
        {
            _cnfBusy = false;
            UpdateCnfState();
        }
    }
}
