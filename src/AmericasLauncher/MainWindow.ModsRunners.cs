// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Mods > Runners tab: shows one card per installed runner listing every mod detected for it
/// (both launcher-managed mods from the Mods tab and loose .dll/.asi/.luau files in its folders).
/// Uninstalled runners are hidden.
/// </summary>
public partial class MainWindow
{
    private (string ModName, RadioButton Pick, TextBlock Status)[] AllModStatusEntries() =>
    [
        ("WorldSmith", ModPickWorldSmith, WorldSmithRunnersText),
        ("MK Trainer VI", ModPickMk, MkRunnersText),
        ("Superhero Mod", ModPickHero, HeroRunnersText),
        ("VR Mod", ModPickVr, VrRunnersText),
        ("Real Car Logos", ModPickLogos, LogosRunnersText),
        ("Welcome to Miami", ModPickMiami, MiamiRunnersText),
        ("x3Inferno", ModPickInferno, InfernoRunnersText),
        ("VI Snow", ModPickSnow, SnowRunnersText),
        ("All Garages99", ModPickGarages, GaragesRunnersText),
        ("Help Me-911", ModPickHelpMe, HelpMeRunnersText),
        ("No Star Glare", ModPickGlare, GlareRunnersText),
        ("Vice Living", ModPickLiving, LivingRunnersText),
        ("iPhone / iOS Phone", ModPickIPhone, IPhoneRunnersText),
        ("Real Brands VI", ModPickBrands, BrandsRunnersText),
        ("Sawgrass", ModPickSawgrass, SawgrassRunnersText),
        ("Auto Indicators", ModPickAutoIndicators, AutoIndicatorsStatusText),
        ("Tennis, Anyone?", ModPickTennisAnyone, TennisAnyoneStatusText),
        ("Leonida Patrol", ModPickLeonidaPatrol, LeonidaPatrolStatusText),
        ("GTO - Zombie Mod", ModPickGtoZombie, GtoZombieStatusText),
        ("GTO-COOP", ModPickGtoCoop, GtoCoopStatusText),
        ("Leonida Outfitters", ModPickLeonidaOutfitters, LeonidaOutfittersStatusText),
        ("VIronMan", ModPickVIronMan, VIronManStatusText),
        ("Protagonist Swap", ModPickProtagonistSwap, ProtagonistSwapStatusText),
        ("Show Me The Logos", ModPickShowMeTheLogos, ShowMeTheLogosStatusText),
        ("DriveHUD", ModPickDriveHud, DriveHudStatusText),
        ("No Honor in Game", ModPickNoHonor, NoHonorStatusText),
        ("Open All Interiors", ModPickOpenAllInteriors, OpenAllInteriorsStatusText),
        ("Taxi Leonida", ModPickTaxiLeonida, TaxiLeonidaStatusText),
        ("BetterSettings VI", ModPickBetterSettingsVi, BetterSettingsViStatusText),
        ("Realistic Trunks", ModPickRealisticTrunks, RealisticTrunksStatusText),
        ("RydeME Partner", ModPickRydeMe, RydeMeStatusText),
        ("Animal Rescue VI", ModPickAnimalRescue, AnimalRescueStatusText),
        ("MTVI (Wheel Mod)", ModPickMtvi, MtviStatusText),
        ("Open Carry", ModPickOpenCarry, OpenCarryStatusText),
        ("Overkill VI", ModPickOverkillVi, OverkillViStatusText),
        ("EatMe", ModPickEatMe, EatMeStatusText),
        ("Better Vehicle Cam", ModPickBetterVehicleCam, BetterVehicleCamStatusText),
        ("Better Exhaust Flames", ModPickBetterExhaustFlames, BetterExhaustFlamesStatusText),
        ("Motorsport Mod", ModPickMotorsportMod, MotorsportModStatusText),
        ("No Relationship", ModPickNoRelationship, NoRelationshipStatusText),
        ("Disable Criminal Profile", ModPickDisableCriminalProfile, DisableCriminalProfileStatusText),
        ("Auto Loot", ModPickAutoLoot, AutoLootStatusText),
        ("Superhuman", ModPickSuperhuman, SuperhumanStatusText),
        ("ViceGarage", ModPickViceGarage, ViceGarageStatusText),
        ("Diamond Casino", ModPickDiamondCasino, DiamondCasinoStatusText),
        ("Villain-FPV", ModPickVillainFpv, VillainFpvStatusText),
        ("Local-Interactive", ModPickLocalInteractive, LocalInteractiveStatusText),
        ("Immersive Lights", ModPickImmersiveLights, ImmersiveLightsStatusText),
        ("Radio Volume", ModPickRadioVolume, RadioVolumeStatusText),
        ("Realistic Damage", ModPickRealisticDamage, RealisticDamageStatusText),
        ("Discord Phone App", ModPickDiscordPhoneApp, DiscordPhoneStatusText),
        ("VI-Emotes", ModPickViEmotes, ViEmotesStatusText),
        ("Realistic Guns and Sounds", ModPickRealisticGuns, RealisticGunsStatusText),
        ("CarSutra: Mod Shop", ModPickCarSutra, CarSutraStatusText),
        ("ViceHustling", ModPickViceHustling, ViceHustlingStatusText),
        ("VISE More Tiles", ModPickMoreAppSlots, MoreAppSlotsStatusText),
        ("Extended Shops", ModPickExtendedShops, ExtendedShopsStatusText),
        ("ViceNET", ModPickViceNet, ViceNetStatusText),
        ("OberDriver", ModPickOberDriver, OberDriverStatusText),
        ("Leonida Exchange", ModPickLeonida, LeonidaRunnersText),
        ("AUXVI", ModPickAuxVi, AuxViStatusText),
        ("Exit Game", ModPickExitGame, ExitGameStatusText),
        ("JF PC Native Controls", ModPickJfPcNativeControls, JfPcStatusText),
        ("Skip Player Inputs", ModPickSkipInputs, SkipInputsStatusText),
        ("Panda Mart", ModPickPandaMart, PandaMartStatusText),
        ("TrueKeys", ModPickTrueKeys, TrueKeysStatusText),
        ("Menyoo", ModPickMenyoo, MenyooRunnersText),
        ("VISE", ModPickVise, ViseStatusText),
        ("ViceHook", ModPickViceHook, ViceHookStatusText),
        ("Fight Club VI", ModPickFightClub, FightClubStatusText),
        ("Custom Radio with Vise Mod", ModPickRadio, RadioRunnersText),
        ("ModMee", ModPickModmee, ModmeeRunnersText),
        ("Variable Weather", ModPickVarIable, VarIableRunnersText),
        ("VI:MP", ModPickVimp, VimpRunnersText),
        ("Achievements", ModPickAchievements, AchievementsRunnersText),
        ("ViceX", ModPickViceX, ViceXRunnersText),
        ("X3 GPS", ModPickX3Gps, X3GpsRunnersText),
        ("Kerosene", ModPickKerosene, KeroseneRunnersText),
    ];

    private void ModsRunnersRefresh_Click(object sender, RoutedEventArgs e) => RefreshModsRunnersTab();

    private void RefreshModsRunnersTab()
    {
        if (ModsRunnersGrid == null) return;
        ModsRunnersGrid.Children.Clear();

        var installed = new List<(string Name, string Dir)>();
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string name, string? exeOrDir, bool isDir = false)
        {
            if (string.IsNullOrWhiteSpace(exeOrDir)) return;
            var dir = isDir ? exeOrDir : (File.Exists(exeOrDir) ? Path.GetDirectoryName(exeOrDir) : null);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            if (seenDirs.Add(dir)) installed.Add((name, dir));
        }

        foreach (var t in ViseTargets())
        {
            if (t.Runner.Id == RunnerIds.Suspect) continue;
            TryAdd(t.Runner.Title, t.ExePath);
        }
        if (SuspectPackage.IsInstalled(false)) TryAdd("Suspect Classic", SuspectPackage.DirFor(false), isDir: true);
        if (SuspectPackage.IsInstalled(true)) TryAdd("Suspect Native", SuspectPackage.DirFor(true), isDir: true);
        if (CoroqService.IsInstalled) TryAdd(BuiltInRunners.Coroq.Title, CoroqService.Dir, isDir: true);
        if (WingVInService.IsInstalled) TryAdd(BuiltInRunners.WingVIn.Title, WingVInService.Dir, isDir: true);
        if (MandyService.IsInstalled) TryAdd(BuiltInRunners.Mandy.Title, MandyService.Dir, isDir: true);

        if (installed.Count == 0)
        {
            ModsRunnersEmptyText.Visibility = Visibility.Visible;
            return;
        }
        ModsRunnersEmptyText.Visibility = Visibility.Collapsed;

        var modEntries = AllModStatusEntries();

        foreach (var (runnerName, runnerDir) in installed)
        {
            var foundMods = new List<(string Label, RadioButton? Pick, string? FilePath)>();
            var addedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Launcher-managed mods matching this runner's title inside their status text.
            var isSuspect = runnerName.StartsWith("Suspect", StringComparison.OrdinalIgnoreCase);
            foreach (var (modName, pick, statusTb) in modEntries)
            {
                var status = statusTb?.Text ?? "";
                if (string.IsNullOrWhiteSpace(status) ||
                    status.Contains("Not installed", StringComparison.OrdinalIgnoreCase))
                    continue;

                var match = status.Contains(runnerName, StringComparison.OrdinalIgnoreCase)
                            || (isSuspect && status.Contains("Suspect", StringComparison.OrdinalIgnoreCase)
                                && !status.Contains("Suspect Classic", StringComparison.OrdinalIgnoreCase)
                                && !status.Contains("Suspect Native", StringComparison.OrdinalIgnoreCase));
                if (match && addedLabels.Add(modName))
                {
                    var label = runnerName == BuiltInRunners.WingVIn.Title && modName == "VISE"
                        ? "VISE (built-in)"
                        : modName;
                    foundMods.Add((label, pick, null));
                }
            }

            // 2. Also scan disk folders for loose .dll / .asi / .luau files not covered by text matching.
            var scanDirs = new List<string>
            {
                Path.Combine(runnerDir, "mods"),
                Path.Combine(runnerDir, "plugins"),
                Path.Combine(runnerDir, "scripts"),
            };
            if (isSuspect) scanDirs.Add(Path.Combine(SuspectPackage.ModsDir));

            foreach (var dir in scanDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        var ext = Path.GetExtension(file);
                        if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                            && !ext.Equals(".asi", StringComparison.OrdinalIgnoreCase)
                            && !ext.Equals(".luau", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var stem = Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrWhiteSpace(stem)) continue;
                        var normalized = stem.Replace('_', ' ').Replace('-', ' ');
                        if (addedLabels.Any(l => l.Replace(" ", "").Contains(stem.Replace("_", "").Replace("-", ""), StringComparison.OrdinalIgnoreCase)
                                                 || stem.Replace("_", "").Replace("-", "").Contains(l.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (addedLabels.Add(normalized))
                            foundMods.Add((Path.GetFileName(file), null, file));
                    }
                }
                catch { /* ignore unreadable folder */ }
            }

            ModsRunnersGrid.Children.Add(BuildRunnerModsCard(runnerName, runnerDir, foundMods));
        }
    }

    private Border BuildRunnerModsCard(string runnerName, string runnerDir, List<(string Label, RadioButton? Pick, string? FilePath)> mods)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

        var openBtn = new Button
        {
            Content = "Open folder",
            Style = (Style)FindResource("CompactSecondaryButton"),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = runnerDir,
        };
        openBtn.Click += (_, _) =>
        {
            var modsDir = Path.Combine(runnerDir, "mods");
            var target = Directory.Exists(modsDir) ? modsDir : runnerDir;
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true }); }
            catch { }
        };
        DockPanel.SetDock(openBtn, Dock.Right);
        header.Children.Add(openBtn);

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = runnerName,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Get("Text.Heading"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var countText = mods.Count == 0 ? "No mods" : mods.Count == 1 ? "1 mod" : $"{mods.Count} mods";
        var countBadge = new Border
        {
            Background = ThemeBrushes.Get(mods.Count > 0 ? "Badge.InfoSurface" : "Surface.Card"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = countText,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrushes.Get(mods.Count > 0 ? "Badge.InfoText" : "Text.Muted"),
            },
        };
        titleStack.Children.Add(countBadge);
        header.Children.Add(titleStack);

        var body = new StackPanel();
        body.Children.Add(header);

        if (mods.Count == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = "No mods installed for this runner yet.",
                FontSize = 12.5,
                Foreground = ThemeBrushes.Get("Text.Muted"),
                Margin = new Thickness(0, 2, 0, 2),
            });
        }
        else
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var (label, pick, filePath) in mods.OrderBy(m => m.Label, StringComparer.OrdinalIgnoreCase))
            {
                var dot = new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = ThemeBrushes.Get(pick != null ? "Status.Success" : "Text.Muted"),
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var textBlock = new TextBlock
                {
                    Text = label,
                    FontSize = 12.5,
                    Foreground = ThemeBrushes.Get("Text.Body"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(dot);
                row.Children.Add(textBlock);

                var trash = new Button
                {
                    Style = (Style)FindResource("FolderRowDangerButton"),
                    Tag = "\uE74D",
                    Width = 26,
                    Height = 26,
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = filePath != null ? $"Delete {label}" : $"Uninstall {label} on the Mods tab",
                };
                if (filePath != null)
                {
                    var pathCopy = filePath;
                    trash.Click += (_, _) =>
                    {
                        if (LocBox.Show($"Delete {label} from {runnerName}?\n\n{pathCopy}",
                                "Delete mod", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                        try
                        {
                            if (File.Exists(pathCopy)) File.Delete(pathCopy);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            LocBox.Show($"Could not delete {label}: {ex.Message}", "Delete mod", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        RefreshModsRunnersTab();
                    };
                }
                else if (pick != null)
                {
                    var pickCopy = pick;
                    trash.Click += (_, _) =>
                    {
                        ModsInstallerTab.IsChecked = true;
                        ModGroupAllTab.IsChecked = true;
                        pickCopy.IsChecked = true;
                        pickCopy.BringIntoView();
                    };
                }

                var chipContent = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(trash, Dock.Right);
                chipContent.Children.Add(trash);

                if (pick != null)
                {
                    var nameBtn = new Button
                    {
                        Content = row,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        Cursor = System.Windows.Input.Cursors.Hand,
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = $"Open {label} on the Mods tab",
                    };
                    var pickCopy = pick;
                    nameBtn.Click += (_, _) =>
                    {
                        ModsInstallerTab.IsChecked = true;
                        ModGroupAllTab.IsChecked = true;
                        pickCopy.IsChecked = true;
                        pickCopy.BringIntoView();
                    };
                    chipContent.Children.Add(nameBtn);
                }
                else
                {
                    chipContent.Children.Add(row);
                }

                wrap.Children.Add(new Border
                {
                    Background = ThemeBrushes.Get("Surface.Card"),
                    BorderBrush = ThemeBrushes.Get("Border.Card"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 3, 4, 3),
                    Margin = new Thickness(0, 0, 8, 8),
                    Child = chipContent,
                });
            }
            body.Children.Add(wrap);
        }

        return new Border
        {
            Background = ThemeBrushes.Get("Surface.Field"),
            BorderBrush = ThemeBrushes.Get("Border.Card"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 14, 14),
            Width = 420,
            VerticalAlignment = VerticalAlignment.Top,
            Child = body,
        };
    }
}
