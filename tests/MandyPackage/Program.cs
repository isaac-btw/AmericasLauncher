// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using AmericasLauncher.Services;

// Mandy reads every shader it finds in shader-replace, so an update that only copies files over the old ones leaves
// shaders of the previous version in use. The saves, mods and cache are in the same folder and must survive.
var root = Path.Combine(Path.GetTempPath(), "mandy-checks-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(root);
    var dir = Path.Combine(root, "mandy");
    string At(string name) => Path.Combine(dir, name);

    Install("v1", ["leonida.exe", "mandy-launcher.exe", "shader-replace/old.dxil", "shader-replace/kept.dxil"]);
    Check(File.ReadAllText(At("leonida.exe")) == "v1" && !File.Exists(At("mandy-launcher.exe")),
        "the runner is installed without Mandy's own launcher");

    string[] player = ["data/save", "mods/mod.dll", "cache/shader", "shader-replace/player.dxil", "D3D12/D3D12Core.dll"];
    foreach (var name in player) Put(At(name), "player");
    // A damaged list must not reach outside the folder, or the player's files in it.
    Put(Path.Combine(root, "outside"), "player");
    File.AppendAllLines(At("mandy-files.txt"), [@"..\outside", "data/save"]);

    Install("v2", ["leonida.exe", "mandy-launcher.exe", "shader-replace/kept.dxil", "shader-replace/new.dxil"]);
    Check(!File.Exists(At("shader-replace/old.dxil")), "a shader the new version no longer has is removed");
    Check(File.ReadAllText(At("shader-replace/kept.dxil")) == "v2" && File.Exists(At("shader-replace/new.dxil")), "the other shaders are updated");
    Check(player.All(name => File.ReadAllText(At(name)) == "player") && File.Exists(Path.Combine(root, "outside")), "player files are kept");

    // An update that fails must leave the version that is installed, and say so.
    using (File.Open(At("shader-replace/kept.dxil"), FileMode.Open, FileAccess.Read, FileShare.None))
        try { Install("v3", ["leonida.exe", "shader-replace/kept.dxil"]); throw new Exception("FAILED: a locked file stops the update"); }
        catch (IOException) { }
    Check(File.ReadAllText(At("leonida.exe")) == "v2" && File.Exists(At("shader-replace/new.dxil"))
        && File.ReadAllText(At("mandy.json")).Contains("v2"), "a failed update restores the previous version");

    // The script refuses a whole request when it does not know one of the names.
    var script = File.ReadAllText(MandyService.RuntimeScriptPath);
    Check(RuntimeScript.Unknown(script, MandyService.Runtimes.Select(r => r.Key)) is [DlssNeuralRendering.Key], "the script knows every runtime in the list but DLSS 5");

    // DLSS without Streamline needs its frame generation beside nvngx_dlss.dll. Removing one component keeps the others.
    string[] runtimes = ["streamline/sl.interposer.dll", "streamline/nvngx_dlssg.dll", "dlss/nvngx_dlssd.dll"];
    foreach (var name in runtimes) Put(At(name), "runtime");
    MandyService.ShareFrameGeneration(dir);
    Check(!File.Exists(At("dlss/nvngx_dlssg.dll")), "frame generation is not added without DLSS");
    Put(At("dlss/nvngx_dlss.dll"), "runtime");
    MandyService.ShareFrameGeneration(dir);
    Check(File.Exists(At("dlss/nvngx_dlssg.dll")), "DLSS has its frame generation");
    MandyService.RemoveRuntime(dir, MandyService.Runtimes.First(r => r.Key == "DLSS"));
    Check(!File.Exists(At("dlss/nvngx_dlss.dll")) && !File.Exists(At("dlss/nvngx_dlssg.dll")) && runtimes.All(name => File.Exists(At(name))),
        "removing DLSS keeps Ray Reconstruction and Streamline");

    string[] neural = ["dlss/nvngx_dlssnr.dll", "dlss-nr-compat/nvngx_dlssnr.dll"];
    foreach (var name in neural) Put(At(name), "runtime");
    MandyService.RemoveRuntime(dir, MandyService.Runtimes.First(r => r.Key == DlssNeuralRendering.Key));
    Check(!neural.Any(name => File.Exists(At(name))) && File.Exists(At("dlss/nvngx_dlssd.dll")), "DLSS 5 is removed for every card");

    using var json = JsonDocument.Parse("""
        [{"tag_name":"v2.9.0","prerelease":false,"assets":[{"name":"mandy-win64.zip","browser_download_url":"u","digest":"sha256:ab"}]},
         {"tag_name":"v2.10.0","prerelease":false,"assets":[{"name":"Mandy.exe","browser_download_url":"u"},{"name":"mandy-win64.zip","browser_download_url":"u","digest":"sha256:cd"}]},
         {"tag_name":"v3.0.0","prerelease":true,"assets":[{"name":"mandy-win64.zip","browser_download_url":"u"}]},
         {"tag_name":"v4.0.0","prerelease":false,"assets":[{"name":"mandy-linux64.tar.gz","browser_download_url":"u"}]}]
        """);
    var releases = MandyService.ReadReleases(json.RootElement);
    Check(MandyService.LatestStable(releases) is { Tag: "v2.10.0", Sha256: "cd" }, "the newest stable Windows release is found");
    Check(MandyService.FindUpdate(releases, "v2.10.0", "stable") == null && MandyService.FindUpdate(releases, "v2.9.0", "stable")?.Tag == "v2.10.0"
        && MandyService.FindUpdate(releases, "v2.10.0", "select")?.Tag == "v3.0.0", "updates follow the chosen channel");
    Console.WriteLine("Mandy package checks passed.");

    void Install(string version, string[] names)
    {
        var zip = Path.Combine(root, version + ".zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var name in names)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(version);
            }
        MandyService.Unpack(zip, dir, new MandyService.State { Tag = version });
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

static void Put(string path, string text)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}

static void Check(bool ok, string what)
{
    if (!ok) throw new Exception("FAILED: " + what);
}
