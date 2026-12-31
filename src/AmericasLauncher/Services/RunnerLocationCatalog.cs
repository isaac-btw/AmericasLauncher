// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

internal static class RunnerLocationCatalog
{
    internal static IReadOnlyList<RunnerLocationTarget> For(RunnerCard card, RunnerStorageResolver paths, string gameFolder)
    {
        var id = card.RunnerId;
        RunnerLocationTarget One(string folder, string[] markers, string? single = null) =>
            new(id, card.Title, folder, markers, SingleFile: single);

        if (card.Cnf is { } cnf)
            return [One(paths.CnfFolder(cnf), cnf == CnfRunner.Gimzzy
                ? [@"bin\launch.ps1"] : [@"bin\larp.exe"]) with { Cnf = cnf }];
        if (card.IsLmb) return [One(LmbService.Root, ["larp-launcher.exe"])];
        if (id == RunnerIds.Bogdy)
            return [new(id, "AMD", BogdyPackage.Root, [BogdyPackage.Exe]),
                new(RunnerInstallPaths.BogdyNvidiaKey, "NVIDIA", BogdyPackage.NvidiaRoot,
                    [BogdyPackage.NvidiaNewExe, BogdyPackage.NvidiaExe])];
        if (id == RunnerIds.Suspect) return [One(SuspectPackage.Root, [])];
        if (id == RunnerIds.Coroq) return [One(CoroqService.Dir, [@"native\coroq-engine.exe"])];
        if (id == RunnerIds.WingVIn) return [One(paths.WingVInRoot, ["WingVIn.exe"])];
        if (id == RunnerIds.Tequila) return [One(TequilaService.Dir, ["tequila.exe"])];
        if (id == RunnerIds.FoxHound) return [One(paths.FoxHoundRoot, ["Foxhound.exe"])];
        if (id == RunnerIds.Anachronic) return [One(paths.AnachronicRoot, [AnachronicPackage.Exe])];
        if (id == RunnerIds.MiniXs) return [One(MiniXsService.Dir, ["MiniXS.exe"])];
        if (id is RunnerIds.Darner or RunnerIds.ReVictory)
        {
            var file = id == RunnerIds.Darner ? "darner.exe" : "victory.exe";
            var folder = id == RunnerIds.Darner ? _darnerFolder() : _reVictoryFolder();
            return [One(folder, [file], file)];

            string _darnerFolder() => RunnerInstallPaths.TryGet(id, out var chosen) ? chosen
                : Path.GetDirectoryName(paths.Executable(id)) ?? gameFolder;
            string _reVictoryFolder() => RunnerInstallPaths.TryGet(id, out var chosen) ? chosen
                : Path.GetDirectoryName(paths.Executable(id)) ?? gameFolder;
        }

        if (card.Profile is not { } profile) return [];
        if (id == RunnerIds.VodkaContinued)
            return [One(RunnerService.VodkaContinuedRoot, [profile.Exe, Path.GetFileName(profile.Exe)])];
        var targets = new List<RunnerLocationTarget>();
        var separate = card.Definition.InstallationMethods.Any(m => m.RequiresBuild())
            && card.Definition.Offers(InstallationKind.GitHubRelease);
        if (card.Definition.InstallationMethods.Any(m => m.RequiresBuild()))
            targets.Add(new(RunnerInstallPaths.SourceKey(id), "Source build", RunnerService.SourceDir(profile),
                [profile.Exe, Path.GetFileName(profile.Exe)], profile.GitUrl, SeparateMethodFolder: separate));
        if (card.Definition.Offers(InstallationKind.GitHubRelease))
            targets.Add(new(id == RunnerIds.Vodka ? id : RunnerInstallPaths.ReleaseKey(id), "Release",
                RunnerService.ReleaseDir(profile), [Path.GetFileName(profile.Exe)], ReleaseRepository: profile.GitUrl, SeparateMethodFolder: separate));
        return targets;
    }
}
