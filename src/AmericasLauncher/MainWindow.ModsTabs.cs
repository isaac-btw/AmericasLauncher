// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;

namespace AmericasLauncher;

// The Mods page: its tabs (Mods, Folders, and Servers once VI:MP is installed), and the list of mods beside the one that is shown.
public partial class MainWindow
{
    private void ModsTab_Checked(object sender, RoutedEventArgs e)
    {
        if (ModsInstallerPanel == null || ModsRunnersPanel == null || ModsFoldersPanel == null || ModsServersPanel == null) return;   // still loading
        ModsInstallerPanel.Visibility = ModsInstallerTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ModsRunnersPanel.Visibility = ModsRunnersTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ModsFoldersPanel.Visibility = ModsFoldersTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ModsServersPanel.Visibility = ModsServersTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (ModsRunnersTab.IsChecked == true) RefreshModsRunnersTab();
        if (ModsServersTab.IsChecked == true && ReferenceEquals(sender, ModsServersTab)) _ = OpenServersPageAsync();
        if (Services.Localizer.Translating) Services.Localizer.ApplyAll();
    }

    /// <summary>Shows one group of mods, or all of them. The mod shown on the right is always one in the list.</summary>
    private void ModGroup_Checked(object sender, RoutedEventArgs e)
    {
        if (ModGroupMultiplayer == null) return;   // still loading
        (RadioButton Tab, StackPanel Group)[] groups =
        [
            (ModGroupTrainersTab, ModGroupTrainers), (ModGroupPcFixesTab, ModGroupPcFixes),
            (ModGroupPhoneTab, ModGroupPhone), (ModGroupFunTab, ModGroupFun),
            (ModGroupMultiplayerTab, ModGroupMultiplayer),
        ];
        var all = ReferenceEquals(sender, ModGroupAllTab);
        if (ModGroupAllTab?.IsChecked == true)
            ApplyModGroupLayout(all: true);
        else
            ApplyModGroupLayout(all: false);
        ModsListScroll.ScrollToTop();
        // The initialized layout already selects only a visible matching card.
        if (_modLikesInitialized && _allModsSortedPanel != null)
        {
            if (Services.Localizer.Translating) Services.Localizer.ApplyAll();
            return;
        }
        foreach (var (tab, group) in groups)
        {
            if (!ReferenceEquals(sender, tab)) continue;
            var picks = group.Children.OfType<WrapPanel>().SelectMany(panel => panel.Children.OfType<RadioButton>()).ToList();
            if (picks.Count > 0 && !picks.Any(pick => pick.IsChecked == true)) picks[0].IsChecked = true;
        }
        if (Services.Localizer.Translating) Services.Localizer.ApplyAll();
    }

    private (FrameworkElement Pick, FrameworkElement Detail)[] ModPickDetailMap() =>
    [
        (ModPickWorldSmith, ModDetailWorldSmith), (ModPickExitGame, ModDetailExitGame), (ModPickTrueKeys, ModDetailTrueKeys), (ModPickMenyoo, ModDetailMenyoo),
        (ModPickRadio, ModDetailRadio), (ModPickModmee, ModDetailModmee), (ModPickAchievements, ModDetailAchievements), (ModPickKerosene, ModDetailKerosene), (ModPickVise, ModDetailVise), (ModPickViceHook, ModDetailViceHook), (ModPickFightClub, ModDetailFightClub), (ModPickOberDriver, ModDetailOberDriver), (ModPickViceNet, ModDetailViceNet), (ModPickExtendedShops, ModDetailExtendedShops), (ModPickViceHustling, ModDetailViceHustling), (ModPickMoreAppSlots, ModDetailMoreAppSlots), (ModPickDiscordPhoneApp, ModDetailDiscordPhoneApp), (ModPickViEmotes, ModDetailViEmotes), (ModPickRealisticGuns, ModDetailRealisticGuns), (ModPickCarSutra, ModDetailCarSutra), (ModPickAutoIndicators, ModDetailAutoIndicators), (ModPickTennisAnyone, ModDetailTennisAnyone), (ModPickLeonidaPatrol, ModDetailLeonidaPatrol), (ModPickGtoZombie, ModDetailGtoZombie), (ModPickGtoCoop, ModDetailGtoCoop), (ModPickLeonidaOutfitters, ModDetailLeonidaOutfitters), (ModPickLocalInteractive, ModDetailLocalInteractive), (ModPickImmersiveLights, ModDetailImmersiveLights), (ModPickRadioVolume, ModDetailRadioVolume), (ModPickRealisticDamage, ModDetailRealisticDamage),
        (ModPickVarIable, ModDetailVarIable), (ModPickVimp, ModDetailVimp), (ModPickLeonida, ModDetailLeonida),
        (ModPickPandaMart, ModDetailPandaMart), (ModPickJfPcNativeControls, ModDetailJfPcNativeControls), (ModPickSkipInputs, ModDetailSkipInputs), (ModPickViceX, ModDetailViceX), (ModPickX3Gps, ModDetailX3Gps),
        (ModPickAuxVi, ModDetailAuxVi),
        (ModPickMk, ModDetailMk), (ModPickHero, ModDetailHero), (ModPickLogos, ModDetailLogos), (ModPickMiami, ModDetailMiami), (ModPickBrands, ModDetailBrands), (ModPickGlare, ModDetailGlare), (ModPickSnow, ModDetailSnow), (ModPickInferno, ModDetailInferno), (ModPickGarages, ModDetailGarages), (ModPickHelpMe, ModDetailHelpMe), (ModPickIPhone, ModDetailIPhone), (ModPickLiving, ModDetailLiving), (ModPickVr, ModDetailVr), (ModPickSawgrass, ModDetailSawgrass),
        (ModPickVIronMan, ModDetailVIronMan), (ModPickProtagonistSwap, ModDetailProtagonistSwap), (ModPickShowMeTheLogos, ModDetailShowMeTheLogos), (ModPickDriveHud, ModDetailDriveHud), (ModPickNoHonor, ModDetailNoHonor), (ModPickOpenAllInteriors, ModDetailOpenAllInteriors), (ModPickTaxiLeonida, ModDetailTaxiLeonida), (ModPickBetterSettingsVi, ModDetailBetterSettingsVi), (ModPickRealisticTrunks, ModDetailRealisticTrunks),
        (ModPickRydeMe, ModDetailRydeMe), (ModPickAnimalRescue, ModDetailAnimalRescue), (ModPickMtvi, ModDetailMtvi), (ModPickOpenCarry, ModDetailOpenCarry), (ModPickOverkillVi, ModDetailOverkillVi), (ModPickEatMe, ModDetailEatMe), (ModPickBetterVehicleCam, ModDetailBetterVehicleCam), (ModPickBetterExhaustFlames, ModDetailBetterExhaustFlames), (ModPickMotorsportMod, ModDetailMotorsportMod), (ModPickNoRelationship, ModDetailNoRelationship), (ModPickDisableCriminalProfile, ModDetailDisableCriminalProfile), (ModPickAutoLoot, ModDetailAutoLoot), (ModPickSuperhuman, ModDetailSuperhuman), (ModPickViceGarage, ModDetailViceGarage), (ModPickDiamondCasino, ModDetailDiamondCasino), (ModPickVillainFpv, ModDetailVillainFpv),
    ];

    private void ModPick_Checked(object sender, RoutedEventArgs e)
    {
        if (ModDetailKerosene == null) return;   // still loading
        foreach (var (pick, detail) in ModPickDetailMap())
            detail.Visibility = ReferenceEquals(pick, sender) ? Visibility.Visible : Visibility.Collapsed;
        if (Services.Localizer.Translating) Services.Localizer.ApplyAll();
    }

    // Runner selection is independent of the category and text search.
    private string? _modRunnerId;
    private void ModRunnerFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string runnerId }) return;
        _modRunnerId = string.IsNullOrEmpty(runnerId) ? null : runnerId;
        if (ModGroupMultiplayer == null) return;
        ApplyModSearchFilter();
        if (Services.Localizer.Translating) Services.Localizer.ApplyAll();
    }

    private void ModSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ModSearchHint != null)
            ModSearchHint.Visibility = string.IsNullOrEmpty(ModSearchBox?.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyModSearchFilter();
    }

    private void ApplyModSearchFilter()
    {
        if (ModGroupMultiplayer == null) return;
        if (_modLikesInitialized && _allModsSortedPanel != null)
        {
            ApplyModGroupLayout(all: ModGroupAllTab?.IsChecked == true);
            ModsListScroll?.ScrollToTop();
            return;
        }
        var query = (ModSearchBox?.Text ?? "").Trim();
        foreach (var (modName, pick, _) in AllModStatusEntries())
        {
            if (pick == null) continue;
            var match = Models.ModRunnerSupport.Supports(pick.Name, _modRunnerId) && (query.Length == 0 || modName.Contains(query, StringComparison.OrdinalIgnoreCase) || Services.Localizer.T(modName).Contains(query, StringComparison.OrdinalIgnoreCase));
            pick.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
