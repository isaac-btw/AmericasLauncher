// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Mandy (github.com/MandyFR/mandy). The release zip is unpacked into %LOCALAPPDATA%\mandy, and leonida.exe is started
/// directly. Saves, settings and the shader cache stay in that folder, apart from those of Mandy's own launcher.
/// </summary>
public static class MandyService
{
    public const string ReleasesPage = "https://github.com/MandyFR/mandy/releases";
    private const string ReleasesApi = "https://api.github.com/repos/MandyFR/mandy/releases?per_page=50";
    private const string AssetName = "mandy-win64.zip";
    private const string ExeName = "leonida.exe";

    // Mandy's launcher is in the same zip. Started from here, it would install a second copy in C:\Mandy.
    private const string OwnLauncher = "mandy-launcher.exe";
    private const string StateName = "mandy.json";
    private const string FileListName = "mandy-files.txt";
    private const string FrameGenerationDll = "nvngx_dlssg.dll";

    public static string Dir => RunnerInstallPaths.ResolveDedicated(RunnerIds.Mandy,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mandy"));

    public static string ExePath => Path.Combine(Dir, ExeName);
    public static string DataDir => Path.Combine(Dir, "data");
    public static string CacheDir => Path.Combine(Dir, "cache");

    /// <summary>leonida.exe loads the mods from the folder beside it.</summary>
    public static string ModsDir => Path.Combine(Dir, "mods");

    public static bool IsInstalled => File.Exists(ExePath);

    /// <summary>A component to download, with a file that shows it is there. Download all skips the optional ones.</summary>
    public sealed record Runtime(string Key, string Label, string Marker, bool Optional = false);

    // The script puts them in the folders leonida.exe reads, in the versions Mandy's own launcher downloads.
    public static readonly Runtime[] Runtimes =
    [
        new("D3D12", "Direct3D 12 Agility SDK", @"D3D12\D3D12Core.dll"),
        new("DLSS", "NVIDIA DLSS", @"dlss\nvngx_dlss.dll"),
        new("DLSSRR", "NVIDIA DLSS Ray Reconstruction", @"dlss\nvngx_dlssd.dll"),
        new("Streamline", "NVIDIA Streamline (DLSS frame generation)", @"streamline\sl.interposer.dll"),
        new("FSR", "AMD FidelityFX", @"fsr\amd_fidelityfx_loader_dx12.dll"),
        new("SDL3", "SDL3 (controllers)", "SDL3.dll"),
        new("XeSS", "Intel XeSS (optional)", @"xess\libxess.dll", Optional: true),
        new("MFG", "Universal MFG-Unlocker, for RTX 20 and 30 (optional)", @"mfg\MFGUnlocker.dll", Optional: true),
        // Not in the script: its own archive, and a file that depends on the card.
        new(DlssNeuralRendering.Key, "NVIDIA DLSS 5 Neural Rendering (optional)", "", Optional: true),
    ];

    public static string RuntimeScriptPath => Path.Combine(AppContext.BaseDirectory, "assets", "lmb", "get-runtimes.ps1");

    public static bool HasRuntime(Runtime runtime) => runtime.Key == DlssNeuralRendering.Key
        ? DlssNeuralRendering.Installed(Dir)
        : File.Exists(Path.Combine(Dir, runtime.Marker));

    /// <summary>
    /// Without Streamline, DLSS looks for its frame generation beside nvngx_dlss.dll and falls back to the driver's older
    /// file, which fails. The script only puts that file in the Streamline folder.
    /// </summary>
    internal static void ShareFrameGeneration(string folder)
    {
        var source = Path.Combine(folder, "streamline", FrameGenerationDll);
        var dlss = Path.Combine(folder, "dlss");
        if (File.Exists(source) && File.Exists(Path.Combine(dlss, "nvngx_dlss.dll")))
            File.Copy(source, Path.Combine(dlss, FrameGenerationDll), overwrite: true);
    }

    internal static void RemoveRuntime(string folder, Runtime runtime)
    {
        RuntimeUninstall.Remove(folder, runtime.Key, runtime.Marker);
        if (runtime.Key is "DLSS" or "Streamline")
            RuntimeUninstall.TryDeleteFile(Path.Combine(folder, "dlss", FrameGenerationDll));
        // RuntimeUninstall only knows the RTX 50 file. RTX 20, 30 and 40 cards have theirs in this folder.
        if (runtime.Key == DlssNeuralRendering.Key)
            RuntimeUninstall.TryDeleteFile(Path.Combine(folder, "dlss-nr-compat", "nvngx_dlssnr.dll"));
    }

    public sealed record Release(string Tag, bool PreRelease, string Url, string? Sha256);

    public sealed class State
    {
        public string? Tag { get; set; }
        /// <summary>"stable": Install Stable, checks stable releases only. "select": a version picked in Select Version.</summary>
        public string Channel { get; set; } = "stable";
    }

    public static State LoadState()
    {
        try
        {
            var path = Path.Combine(Dir, StateName);
            if (File.Exists(path)) return JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new State();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return new State();
    }

    /// <summary>The releases that ship the Windows zip, newest version first.</summary>
    public static async Task<List<Release>> GetReleasesAsync()
    {
        using var doc = JsonDocument.Parse(await VodkaSource.Http.GetStringAsync(ReleasesApi));
        return ReadReleases(doc.RootElement);
    }

    internal static List<Release> ReadReleases(JsonElement root)
    {
        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static bool Flag(JsonElement e, string name) =>
            e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

        var list = new List<Release>();
        foreach (var release in root.EnumerateArray())
        {
            if (Flag(release, "draft") || Text(release, "tag_name") is not { Length: > 0 } tag
                || !release.TryGetProperty("assets", out var assets)) continue;
            foreach (var asset in assets.EnumerateArray())
            {
                if (!string.Equals(Text(asset, "name"), AssetName, StringComparison.OrdinalIgnoreCase)
                    || Text(asset, "browser_download_url") is not { Length: > 0 } url) continue;
                var digest = Text(asset, "digest");
                list.Add(new Release(tag, Flag(release, "prerelease"), url,
                    digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? digest["sha256:".Length..] : null));
                break;
            }
        }
        return list.OrderByDescending(r => r.Tag, Comparer<string>.Create(TequilaService.CompareVersions)).ToList();
    }

    public static Release? LatestStable(IEnumerable<Release> releases) => releases.FirstOrDefault(r => !r.PreRelease);

    /// <summary>The newer release to offer, or null. An installation without a known version is offered the newest one.</summary>
    public static Release? FindUpdate(IEnumerable<Release> releases, string? installedTag, string channel)
    {
        var newest = channel == "stable" ? LatestStable(releases) : releases.FirstOrDefault();
        if (newest == null || string.IsNullOrEmpty(installedTag)) return newest;
        return TequilaService.CompareVersions(newest.Tag, installedTag) > 0 ? newest : null;
    }

    public static async Task InstallAsync(HttpClient http, Release release, string channel, Action<string> status)
    {
        if (release.Sha256 == null) throw new InvalidDataException($"GitHub lists no SHA-256 for Mandy {release.Tag}.");
        var zip = Path.Combine(Path.GetTempPath(), $"mandy-{Guid.NewGuid():N}.zip");
        try
        {
            status($"Downloading Mandy {release.Tag}...");
            var progress = new DownloadProgress(text => status($"Downloading Mandy {release.Tag}... {text}"));
            await ReleaseDownload.DownloadAsync(http, release.Url, zip, progress.Report);

            status("Checking the download...");
            await using (var file = File.OpenRead(zip))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(file));
                if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download does not match the release checksum.");
            }

            status("Unpacking...");
            Unpack(zip, Dir, new State { Tag = release.Tag, Channel = channel });
        }
        finally
        {
            try { File.Delete(zip); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Only our temporary file remains. */ }
        }
    }

    /// <summary>
    /// Puts a release in <paramref name="folder"/>, then removes the files of the previous release that this one no longer
    /// has: leonida.exe uses every shader it finds in shader-replace. Only files the launcher listed when it installed
    /// them are removed. The version and the file list are part of the package, so a failed update restores them too.
    /// </summary>
    internal static void Unpack(string zip, string folder, State state)
    {
        folder = RunnerPackage.ResolveLinks(folder);
        var before = ReadFileList(folder);
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RunnerPackage.Install(zip, folder, ExeName, IsPlayerFile, package =>
        {
            File.Delete(Path.Combine(package, OwnLauncher));
            installed.UnionWith(Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(package, file)));
            File.WriteAllLines(Path.Combine(package, FileListName), installed.Order(StringComparer.OrdinalIgnoreCase));
            File.WriteAllText(Path.Combine(package, StateName), JsonSerializer.Serialize(state));
        });

        var root = folder + Path.DirectorySeparatorChar;
        foreach (var name in before)
        {
            if (installed.Contains(name) || IsPlayerFile(name)) continue;
            var path = Path.GetFullPath(Path.Combine(folder, name));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
            RunnerPackage.RequireRealFolder(Path.GetDirectoryName(path)!);
            File.Delete(path);
        }
    }

    private static string[] ReadFileList(string folder)
    {
        var path = Path.Combine(folder, FileListName);
        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }

    private static bool IsPlayerFile(string name) =>
        name.Replace('/', '\\').Split('\\', 2)[0].ToLowerInvariant() is "data" or "mods" or "cache";

    /// <summary>Keeps everything Mandy writes inside its folder. Its defaults are shared with other builds (%LOCALAPPDATA%\leonida).</summary>
    public static Dictionary<string, string?> LaunchEnvironment(string gameFolder) => new()
    {
        ["LEONIDA_GAME_DIR"] = gameFolder,
        ["LEONIDA_DATA_DIR"] = DataDir,
        ["LEONIDA_CACHE_DIR"] = CacheDir,
        ["NO_COLOR"] = "1"
    };

    public static string PlayArguments(string gameExe, bool seriesX) =>
        $"run \"{gameExe}\" --execute --console {(seriesX ? "series-x" : "series-s")}";
}
