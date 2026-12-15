// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

/// <summary>BUILD_AMD.ps1 publishes a separate directory for every successful build, including its shaders.</summary>
internal static class BogdyBuild
{
    public static string? OutputDirectory(string line)
    {
        if (line.StartsWith("BUILT=", StringComparison.Ordinal)) return line["BUILT=".Length..].Trim();
        if (line.StartsWith("APPLICATION_BUILD=", StringComparison.Ordinal)) return line["APPLICATION_BUILD=".Length..].Trim();
        return null;
    }

    // Only accept this build's reported directory directly under build\artifacts. An old timestamped build
    // (or the old target\release\victory.exe) must never make a failed or incomplete build look successful.
    public static string? RelativeExe(string source, string? output)
    {
        if (string.IsNullOrWhiteSpace(output) || !Path.IsPathFullyQualified(output)) return null;
        try
        {
            var artifacts = new DirectoryInfo(Path.Combine(source, "build", "artifacts"));
            var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(output));
            if (!artifacts.FullName.Equals(folder.Parent?.FullName, StringComparison.OrdinalIgnoreCase)) return null;
            var exe = new FileInfo(Path.Combine(folder.FullName, "victory-amd.exe"));
            if (!exe.Exists || exe.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || artifacts.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || artifacts.Parent!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return Path.GetRelativePath(source, exe.FullName);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static readonly string[] RuntimeFiles =
    [
        Path.Combine("D3D12", "D3D12Core.dll"),
        Path.Combine("fsr", "amd_fidelityfx_loader_dx12.dll"),
        Path.Combine("fsr", "amd_fidelityfx_upscaler_dx12.dll"),
        Path.Combine("fsr", "amd_fidelityfx_framegeneration_dx12.dll"),
        "SDL3.dll",
    ];

    public static string CheckDepsArguments(string script, string rootDir) =>
        $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Root \"{rootDir}\"";

    /// <summary>
    /// BUILD_AMD.ps1 places victory-amd.exe in build\artifacts\&lt;build&gt;\, whereas PLAY_AMD.ps1 calls
    /// CHECK_DEPS_AMD.ps1 with -Root set to the source root. Keep victory-amd.exe staged in the source root
    /// so PLAY_AMD.ps1's preflight passes, and mirror the runtime DLLs between the artifact folder and root
    /// so the launched exe always finds D3D12Core.dll, FSR, and SDL3.dll beside itself.
    /// </summary>
    public static void MirrorLaunchFiles(string sourceDir, string executable)
    {
        if (!File.Exists(executable)) return;
        var exeDir = Path.GetDirectoryName(executable);
        if (string.IsNullOrWhiteSpace(exeDir)) return;
        var fullSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDir));
        var fullExeDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exeDir));
        if (string.Equals(fullSource, fullExeDir, StringComparison.OrdinalIgnoreCase)) return;

        var rootExe = Path.Combine(fullSource, "victory-amd.exe");
        File.Copy(executable, rootExe, overwrite: true);

        foreach (var rel in RuntimeFiles)
        {
            var inExe = Path.Combine(fullExeDir, rel);
            var inRoot = Path.Combine(fullSource, rel);
            if (File.Exists(inExe) && !File.Exists(inRoot))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(inRoot)!);
                File.Copy(inExe, inRoot, overwrite: false);
            }
            else if (File.Exists(inRoot) && !File.Exists(inExe))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(inExe)!);
                File.Copy(inRoot, inExe, overwrite: false);
            }
        }
    }

    public static string PlayArguments(string script, string executable, string gameExe) =>
        $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Executable \"{executable}\" " +
        $"-GameDirectory \"{Path.Combine(Path.GetDirectoryName(gameExe)!, ".")}\"";
}
