// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

using static StorageFixture;

internal static partial class StorageChecks
{
    internal static void PathGuards()
    {
        using var f = new StorageFixture();
        var adopted = f.CommunityFolder;
        f.Storage.UseCnfFolder(CnfRunner.Community, adopted, adopted: true);
        f.Config.CnfCommunityTag = "v1";
        f.Put(Path.Combine(adopted, "cache", "shader"));
        f.Put(Path.Combine(adopted, "bin", "larp.exe"));
        f.Put(Path.Combine(adopted, "series-x.cmd"));
        f.Put(f.At("pipeline", "file"));
        f.Put(f.At("game", "game.exe"));
        f.Put(f.At("vodka-data", "cache", "shader"));
        f.Put(f.At("vodka-data", "data", "save"));

        bool Protected(string path) => f.Storage.Protects(path);
        StorageBlockReason CacheReason(string path)
        {
            var previous = RunnerService.CustomCacheRoot;
            try
            {
                RunnerService.CustomCacheRoot = path;
                return f.Storage.PlanRemoval(new("", StorageTarget.PipelineCache)).Reason;
            }
            finally { RunnerService.CustomCacheRoot = previous; }
        }

        bool CacheProtected(string path) => CacheReason(path) != StorageBlockReason.None;
        var gameSubfolder = Directory.CreateDirectory(f.At("game", "subfolder")).FullName;
        Check(CacheReason(gameSubfolder) == StorageBlockReason.SystemPath, "game descendants report system protection");
        Check(CacheReason(f.Config.GameFolder) == StorageBlockReason.SystemPath, "game folder reports system protection");
        Check(Protected(adopted) && CacheReason(Path.Combine(adopted, "cache")) == StorageBlockReason.PlayerCopy,
            "a detected version does not let pipeline cleanup touch an adopted CNF copy");
        Check(Protected(f.Config.GameFolder) && Protected(gameSubfolder), "game and descendants protected");
        Check(!CacheProtected(f.At("pipeline")) && !CacheProtected(f.At("vodka-data", "cache")), "separate caches eligible");
        Check(CacheProtected(f.At("vodka-data")) && CacheProtected(f.At("vodka-data", "data")), "cache cannot be a data root");
        f.Options.Set(f.Custom.Id, new RunnerLaunchOptions { Env = new() { ["LARP_DATA_DIR"] = f.At("pipeline", "data") } });
        Check(CacheReason(f.At("pipeline")) == StorageBlockReason.LaunchOptions, "launch options protect redirected data");
        f.Options.Set(f.Custom.Id, new RunnerLaunchOptions());
        SaveJunction.Create(f.At("alias"), f.At("pipeline"));
        try { Check(CacheReason(f.At("alias")) == StorageBlockReason.LinkedDirectory, "junction cannot be used as cache root"); }
        finally { SaveJunction.Remove(f.At("alias"), f.At("pipeline")); }
        var old = Environment.GetEnvironmentVariable("LARP_MODS_DIR");
        try
        {
            Environment.SetEnvironmentVariable("LARP_MODS_DIR", f.At("pipeline", "mods"));
            Check(f.Storage.PlanRemoval(new("", StorageTarget.PipelineCache)).Reason == StorageBlockReason.EnvironmentPath,
                "process redirects protect cache");
        }
        finally { Environment.SetEnvironmentVariable("LARP_MODS_DIR", old); }

        // Anachronic keeps saves in "data-series-s", which RunnerCleanup would delete: nothing may remove or clear its folder.
        var anachronic = f.At("home", "AmericasLauncher", "anachronic");
        f.Put(Path.Combine(anachronic, "Anachronic.exe"));
        f.Put(Path.Combine(anachronic, "data-series-s", "save"));
        Check(CacheProtected(anachronic) && CacheProtected(Path.Combine(anachronic, "data-series-s")), "Anachronic's default folder cannot be a cache");
        f.Storage.UsePlayerFolder(RunnerIds.Anachronic, f.At("own-anachronic"));
        Check(f.Paths.AnachronicRoot == f.At("own-anachronic") && Protected(f.At("own-anachronic")), "a chosen Anachronic folder is protected");
        f.Storage.SetInstallFolder(RunnerIds.Anachronic, f.At("located-anachronic"));
        Check(f.Paths.AnachronicRoot == f.At("located-anachronic") && Protected(f.At("located-anachronic")), "a folder saved under Runner locations is used and protected");
        f.Storage.SetInstallFolder(RunnerIds.Anachronic, null);
        Check(f.Paths.AnachronicRoot == f.At("own-anachronic"), "without it the chosen Anachronic folder counts again");
        Check(!f.Storage.PlanReset().Any(t => t.Folder.StartsWith(anachronic, StringComparison.OrdinalIgnoreCase)), "Cool Start leaves Anachronic alone");
        foreach (var id in new[] { RunnerIds.Anachronic, RunnerIds.Bogdy, RunnerIds.Lmb, RunnerIds.MiniXs, "..", "unknown" })
            Check(!f.Storage.PlanRemoval(new(id, StorageTarget.Installation)).Allowed, $"no generic removal for {id}");
    }

    internal static async Task SourceAndRelease()
    {
        using var f = new StorageFixture();
        var source = f.CustomSource;
        var release = f.CustomRelease;
        f.Put(Path.Combine(source, "built.exe"));
        f.Put(Path.Combine(source, "data", "save"));
        var packaged = f.Put(Path.Combine(release, "release.exe"));
        var gameFile = f.Put(f.At("game", "game.exe"));
        bool Protected(string path) => f.Storage.Protects(path);
        bool CanRemoveBuild() => f.Storage.CanRemoveBuild(f.Custom);
        Check(CanRemoveBuild(), "custom source and release are eligible");
        RunnerService.Linked[f.Custom.Id] = gameFile;
        Check(!CanRemoveBuild(), "linked build refused");
        RunnerService.Linked.Clear();
        f.Config.PlayerRunnerFolders.Add(source);
        Check(f.Storage.PlanRemoval(new(f.Custom.Id, StorageTarget.Source)).Reason == StorageBlockReason.PlayerCopy,
            "adopted source reports player copy");
        Check(Protected(source) && Protected(Path.GetDirectoryName(source)!) && Protected(Path.Combine(source, "data")), "adopted copy and overlapping paths protected");
        var customEntry = (await f.Storage.InventoryAsync()).Single(entry => entry.RunnerId == f.Custom.Id);
        var options = f.Storage.GetRowRemovalOptions(customEntry);
        Check(options.Available.Single().Location == release && options.Blocked.Single().Reason == StorageBlockReason.PlayerCopy,
            "protected source leaves release independently removable");
        f.Config.PlayerRunnerFolders.Add(release);
        options = f.Storage.GetRowRemovalOptions(customEntry);
        Check(options.Available.Length == 0 && options.Blocked.Length == 2
            && options.Blocked.All(d => d.Reason == StorageBlockReason.PlayerCopy)
            && options.Blocked.Any(d => d.Plan?.Location == source) && options.Blocked.Any(d => d.Plan?.Location == release),
            "player protection covers both the source and release");
        f.Config.PlayerRunnerFolders.Clear();
        options = f.Storage.GetRowRemovalOptions(customEntry);
        Check(options.Blocked.Length == 0 && options.Available.Select(plan => plan.Location).SequenceEqual([source, release]),
            "source and release need separate confirmations");
        f.Storage.SetLinkedRunner(f.Custom, packaged);
        f.Storage.SetLinkedRunner(f.Custom, null);
        Check(File.Exists(packaged) && !f.Config.LinkedRunners.ContainsKey(f.Custom.Id), "unlink never removes player files");
    }

    internal static async Task CoolStart()
    {
        using var f = new StorageFixture();
        f.Storage.SetRunnersRoot("");
        var pipeline = f.Put(f.At("pipeline", "file"));
        var cnf = f.At("home", "CNF-Larp-Community");
        var exe = f.Put(Path.Combine(cnf, "bin", "larp.exe"));
        f.Put(Path.Combine(cnf, "series-x.cmd"));
        var cnfSave = f.Put(Path.Combine(cnf, "data", "title", "saves", "slot"));
        var reset = new ResetTarget(RunnerIds.CnfCommunity, cnf);
        Check(f.Storage.PlanReset().SequenceEqual([reset]), "Cool Start lists only the managed installation");

        f.Config.PlayerRunnerFolders.Add(cnf);
        Check(!await f.Storage.ResetAsync(reset) && File.Exists(exe), "Cool Start rechecks ownership");
        f.Config.PlayerRunnerFolders.Remove(cnf);
        Check(await f.Storage.ResetAsync(reset) && !File.Exists(exe) && File.Exists(cnfSave) && File.Exists(pipeline),
            "Cool Start retains player data and custom cache");
    }

    internal static async Task SharedProgress()
    {
        using var f = new StorageFixture();
        var community = new StorageRequest(RunnerIds.CnfCommunity, StorageTarget.Installation);
        var cnf = f.CommunityFolder;
        var cnfCache = f.Put(Path.Combine(cnf, "cache", "entry"));
        var exe = f.Put(Path.Combine(cnf, "bin", "larp.exe"));
        f.Put(Path.Combine(cnf, "series-x.cmd"));
        var member = new SharedSaves.Runner(community.RunnerId, "Community", Path.Combine(cnf, "data", "title", "saves"));
        var peer = new SharedSaves.Runner(RunnerIds.CnfAmd, "AMD", f.At("peer", "data", "title", "saves"));
        var memberSave = f.Put(Path.Combine(member.Folder, "community-save"));
        var peerSave = f.Put(Path.Combine(peer.Folder, "amd-save"));
        var slot = Path.Combine("user", "profile", "SARC0000", "v18");
        Directory.CreateDirectory(Path.Combine(member.Folder, slot));
        var header = new byte[296];
        BitConverter.GetBytes(1796068800L).CopyTo(header, 16);
        System.Text.Encoding.Unicode.GetBytes("Storage test").CopyTo(header, 36);
        File.WriteAllBytes(Path.Combine(member.Folder, slot, "1"), header);
        f.Put(Path.Combine(member.Folder, slot, "0"));
        var beforeSharing = f.Plan(community.RunnerId, community.Target);
        f.Shared.Enable([member, peer], member);
        try
        {
            File.WriteAllText(Path.Combine(member.Folder, slot, "0"), "shared progress");
            Check(!f.Storage.PlanReset().Any(t => t.Folder == cnf), "Cool Start skips shared installations");
            var result = await f.Storage.RemoveAsync(beforeSharing, RemovalMode.RemoveAll);
            Check(!result.Allowed && File.Exists(exe) && File.Exists(cnfCache),
                "enabling sharing invalidates an earlier uninstall confirmation");
            var moved = f.At("CNF-Larp-Community");
            await Refused(IsSharedTarget, () => f.MoveAsync(RunnerIds.CnfCommunity, cnf, f.At()),
                "Shared Saves blocks moving a participating installation");
            Check(f.Paths.CnfFolder(CnfRunner.Community) == cnf && !Directory.Exists(moved)
                && SaveJunction.PointsTo(member.Folder, f.Shared.Folder), "blocked move keeps shared membership");
            var cachePlan = f.Plan(community.RunnerId, StorageTarget.Cache);
            using (f.Shared.Lock())
                await Refused(IsSharingViolation, () => f.Storage.RemoveAsync(cachePlan, RemovalMode.RemoveAll),
                    "active shared writer prevents changes");
            Check((await f.Storage.RemoveAsync(cachePlan, RemovalMode.RemoveAll)).Allowed && !File.Exists(cnfCache),
                "sibling cache independent of shared progress");
            var participants = f.Shared.Read()!.Runners;
            Check(participants.Count == 2 && participants.Select(r => (r.Id, r.Folder)).ToHashSet()
                .SetEquals([(member.Id, member.Folder), (peer.Id, peer.Folder)])
                && SaveJunction.PointsTo(member.Folder, f.Shared.Folder) && SaveJunction.PointsTo(peer.Folder, f.Shared.Folder),
                "cache cleanup preserves both shared participants and junctions");
            Check(File.ReadAllText(Path.Combine(peer.Folder, slot, "0")) == "shared progress"
                && File.ReadAllText(Path.Combine(member.Folder, slot, "0")) == "shared progress",
                "both runners retain the latest shared progress");
        }
        finally { f.Shared.Disable(); }
        Check(File.ReadAllText(memberSave) == "fixture" && File.ReadAllText(peerSave) == "fixture"
            && File.ReadAllText(Path.Combine(member.Folder, slot, "0")) == "fixture",
            "turning sharing off restores each runner's original files");
    }
}
