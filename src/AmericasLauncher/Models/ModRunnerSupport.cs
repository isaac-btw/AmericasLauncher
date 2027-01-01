// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Models;

// Filter metadata comes from the launcher's installation target lists and declared support.
// A listed target still needs the required runner/VISE version; this catalog does not install mods.
internal static class ModRunnerSupport
{
    internal static IReadOnlyList<string> SupportedIds(string card) => card switch
    {
        "ModPickWorldSmith" or "ModPickMk" or "ModPickVr" or "ModPickLogos" or "ModPickMiami" or "ModPickInferno" or "ModPickSnow" or "ModPickProtagonistSwap" or "ModPickDriveHud" or "ModPickLocalInteractive" or "ModPickCarSutra" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickHero" or "ModPickGarages" or "ModPickHelpMe" or "ModPickGlare" or "ModPickLiving" or "ModPickIPhone" or "ModPickBrands" or "ModPickTennisAnyone" or "ModPickLeonidaPatrol" or "ModPickGtoZombie" or "ModPickLeonidaOutfitters" or "ModPickVIronMan" or "ModPickShowMeTheLogos" or "ModPickNoHonor" or "ModPickOpenAllInteriors" or "ModPickTaxiLeonida" or "ModPickBetterSettingsVi" or "ModPickRealisticTrunks" or "ModPickAutoIndicators" or "ModPickImmersiveLights" or "ModPickRadioVolume" or "ModPickRealisticDamage" or "ModPickDiscordPhoneApp" or "ModPickRealisticGuns" or "ModPickViEmotes" or "ModPickViceHustling" or "ModPickMoreAppSlots" or "ModPickExtendedShops" or "ModPickViceNet" or "ModPickOberDriver" or "ModPickLeonida" or "ModPickRydeMe" or "ModPickAnimalRescue" or "ModPickMtvi" or "ModPickOpenCarry" or "ModPickOverkillVi" or "ModPickEatMe" or "ModPickBetterVehicleCam" or "ModPickBetterExhaustFlames" or "ModPickMotorsportMod" or "ModPickNoRelationship" or "ModPickDisableCriminalProfile" or "ModPickAutoLoot" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.ReVictory, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickSawgrass" => [],
        "ModPickAuxVi" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.ReVictory, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna],
        "ModPickExitGame" => [RunnerIds.Bogdy, RunnerIds.CnfCommunity, RunnerIds.Lmb, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna],
        "ModPickJfPcNativeControls" => [RunnerIds.Bogdy, RunnerIds.CnfCommunity, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickSkipInputs" => [RunnerIds.Bogdy, RunnerIds.CnfCommunity, RunnerIds.Lmb, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna],
        "ModPickPandaMart" or "ModPickTrueKeys" => [RunnerIds.Vodka, RunnerIds.VodkaContinued],
        "ModPickMenyoo" or "ModPickModmee" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.CnfOriginal, RunnerIds.Darner, RunnerIds.Kovak, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.ReVictory, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickVise" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.Coroq, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.ReVictory, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickRadio" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.CnfOriginal, RunnerIds.Lmb, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickVarIable" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.Kovak, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickVimp" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        "ModPickAchievements" => [RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued],
        "ModPickViceX" or "ModPickX3Gps" => [RunnerIds.CnfCommunity, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna],
        "ModPickKerosene" => [RunnerIds.Bogdy, RunnerIds.CnfAmd, RunnerIds.CnfCommunity, RunnerIds.CnfGimzzy, RunnerIds.CnfOriginal, RunnerIds.Darner, RunnerIds.Lmb, RunnerIds.MiniXs, RunnerIds.ReVictory, RunnerIds.Suspect, RunnerIds.Tequila, RunnerIds.Vodka, RunnerIds.VodkaContinued, RunnerIds.VodkaRdna, RunnerIds.WingVIn],
        _ => [],
    };
    internal static bool Supports(string card, string? runnerId) =>
        string.IsNullOrEmpty(runnerId) || SupportedIds(card).Contains(runnerId, StringComparer.OrdinalIgnoreCase);
}
