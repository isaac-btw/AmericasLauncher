// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace AmericasLauncher.Services;

/// <summary>One line of the setup check: what was looked at, where, and what to do when it is not right.</summary>
public sealed record PreflightItem(string Name, string Path, string? Fix)
{
    public bool Ok => Fix == null;
}

/// <summary>
/// A read-only look at what Play needs before a runner starts: the runner's exe, its Direct3D 12 runtime, the game
/// folder and exe, the game files the runners read first, and a data folder that can be written to. Nothing is
/// created, written, moved or downloaded, so a problem found here is a setup problem and not a runner crash.
/// </summary>
internal static class RunnerPreflight
{
    internal const string NotSelected = "(not selected)";

    /// <param name="runnerName">The runner's name as the card shows it.</param>
    /// <param name="runnerExe">The executable Play starts.</param>
    /// <param name="d3d12Marker">The Agility SDK file beside the runner's exe, or null when the runner does not need it.</param>
    /// <param name="saveFolder">The folder the runner keeps its saves and settings in; null when the launch options make it unclear.</param>
    /// <param name="nativeExe">Vodka Continued's native renderer when it is turned on: Play then starts this program. Null otherwise.</param>
    /// <param name="nativeRefusal">Why this PC cannot run the native renderer, or null.</param>
    internal static IReadOnlyList<PreflightItem> Check(string runnerName, string runnerExe, string? d3d12Marker,
        string gameFolder, string gameExe, string? saveFolder, string? nativeExe = null, string? nativeRefusal = null)
    {
        var items = new List<PreflightItem>();

        // The runner.
        items.Add(new(runnerName, Shown(runnerExe),
            !File.Exists(runnerExe) ? $"Click 'Install' to install {runnerName}."
            : !CanRead(runnerExe) ? "Windows does not let the launcher read this file. Check that your antivirus has not " +
                                    $"quarantined it, then click 'Install' for {runnerName}."
            : null));
        if (d3d12Marker != null)
        {
            var runnerDir = Path.GetDirectoryName(runnerExe);
            var d3d12 = string.IsNullOrEmpty(runnerDir) ? d3d12Marker : Path.Combine(runnerDir, d3d12Marker);
            items.Add(new("Direct3D 12 Agility SDK", d3d12,
                File.Exists(d3d12) ? null
                    : "Open 'Runtime' and install the Direct3D 12 Agility SDK. Play also downloads it before the game starts."));
        }

        if (nativeExe != null)
            items.Add(new("Native PC renderer", nativeExe,
                nativeRefusal != null ? nativeRefusal + " Turn it off in Game Settings."
                : !File.Exists(nativeExe) ? "The native renderer is missing. Install Vodka Continued 1.1.2 or newer, or turn it off in Game Settings."
                : !CanRead(nativeExe) ? "Windows does not let the launcher read this file. Check that your antivirus has not quarantined it."
                : null));

        // The game.
        var folderOk = !string.IsNullOrWhiteSpace(gameFolder) && Path.IsPathFullyQualified(gameFolder) && Directory.Exists(gameFolder);
        items.Add(new("Game Folder", Shown(gameFolder),
            !folderOk ? "In Settings, select the folder containing your game files."
            : !CanList(gameFolder) ? "Windows does not let the launcher open this folder. Check its permissions, or copy the game files to a folder you own."
            : null));
        var exeProblem = folderOk ? GamePaths.Problem(gameFolder, gameExe)
            : GamePaths.GameExeExists(gameExe) ? null : GamePaths.ChooseGameExe;
        if (exeProblem == null && !CanRead(gameExe))
            exeProblem = "Windows does not let the launcher read the game's exe. Check that your antivirus has not quarantined it.";
        items.Add(new("Game Exe", Shown(gameExe), exeProblem));

        // The game's data beside its exe. Only worth a look when the exe is the game. A dump without this texture file
        // stops with an assertion after the title screen (the same check as RunDiagnosis).
        if (exeProblem == null && Path.GetDirectoryName(gameExe) is { Length: > 0 } gameDir)
        {
            var data = Path.Combine(gameDir, "data");
            var texture = Path.Combine(data, "ttdb", "graphics", "ttdb_graphics.ttpf");
            items.Add(!Directory.Exists(data)
                ? new("Game data", data, "There is no data folder beside the game's exe. Copy the complete game files again.")
                : new("Game data", texture, File.Exists(texture) ? null
                    : "Copy the game files again; incomplete dumps often leave out the data\\ttdb\\graphics folder."));
        }

        // Where the runner writes saves and settings.
        items.Add(saveFolder == null
            ? new("Save folder", "LARP_DATA_DIR", "Check the data folder in Launch Options: the launcher cannot tell where the saves go.")
            : new("Save folder", saveFolder, SaveFolderProblem(saveFolder)));
        return items;
    }

    private static string Shown(string path) => string.IsNullOrWhiteSpace(path) ? NotSelected : path;

    private static string? SaveFolderProblem(string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) return "The data folder in Launch Options is not a full path. Set a full path, such as D:\\Vodka\\data.";
        // A first run creates the folder: the nearest folder that is there must take new files.
        var existing = folder;
        while (existing != null && !Directory.Exists(existing))
        {
            if (File.Exists(existing)) return "A file is in the way of this folder: " + existing + ". Rename or move that file.";
            existing = Path.GetDirectoryName(existing);
        }
        if (existing == null) return "The drive of this folder is not there. Connect the drive, or choose another data folder.";
        return CanWriteFolder(existing) ? null
            : "Windows does not allow new files in " + existing + ". Check the folder's permissions and that the drive is not " +
              "read-only, or choose another data folder.";
    }

    private static bool CanRead(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool CanList(string folder)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Asks Windows for the right to add files and folders without adding any: the folder is opened with that access and
    /// closed again, so the permissions and a read-only drive are checked and nothing on the disk changes.
    /// </summary>
    internal static bool CanWriteFolder(string folder)
    {
        using var handle = PInvoke.CreateFile(folder,
            (uint)(FILE_ACCESS_RIGHTS.FILE_ADD_FILE | FILE_ACCESS_RIGHTS.FILE_ADD_SUBDIRECTORY),
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE, null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, null);
        return !handle.IsInvalid;
    }
}
