# How runners work

A runner can appear on several screens. One launcher window has one card per
runner, so selecting it from Home and selecting it in a list reach the same
state. Paths below start at [src/AmericasLauncher](../../src/AmericasLauncher/).

## Identity and registration

| Question | Where to look |
| --- | --- |
| Which ID goes in settings or a shortcut? | [RunnerIds](../../src/AmericasLauncher/Models/RunnerIds.cs) defines stable built-in IDs and reserved tokens. |
| Which name should a player see? | [BuiltInRunners](../../src/AmericasLauncher/Models/BuiltInRunners.cs) supplies titles. Use `card.Title` or `profile.DisplayName` to include custom names. |
| What can a runner do? | [RunnerDefinition](../../src/AmericasLauncher/Models/RunnerDefinition.cs) describes installation methods, capabilities, launch options and how to connect an existing copy. |
| Which picture does a card show? | [RunnerLogos](../../src/AmericasLauncher/Services/RunnerLogos.cs) finds the build on portwatch-vi.xyz by its repository, else by its title. A build without a picture there keeps its cut of the cover art. An icon on Imgur is not used, because Imgur sends blocked countries a notice in its place. A new runner needs no extra step, unless PortWatch lists it under another repository and name: then add it to `PortwatchNames`. |
| Where does a card appear? | [RunnerRegistry](../../src/AmericasLauncher/Models/RunnerRegistry.cs) indexes profiles and cards and produces the lists for each entry point. |
| What can change at runtime? | [RunnerProfile](../../src/AmericasLauncher/Models/RunnerProfile.cs) carries configuration and health. [RunnerCard](../../src/AmericasLauncher/Models/RunnerCard.cs) exposes list state such as favourites. CNF and LMB cards have no profile. |

`Data/runners.json` supplies profile data such as repositories and build commands.
The file can contain user edits. A hand-added Git profile uses the fallback in
`GetProfileDefinition`. The built-in custom slots also support installing a
release. Dedicated downloads can have a profile created by the registry.

Use `FindCard` when resolving a saved ID. A missing card can mean that the player
removed a profile. Keep that selection empty. For a rule specific to a built-in,
compare its normalized definition ID. A profile loaded as `Vodka` retains that
spelling in `profile.Id` while `profile.Definition.Id` matches `RunnerIds.Vodka`.
`RunnerIdMigration.Run` handles legacy settings and shortcut arguments at startup.

```csharp
var usesExternalConsole = card.Definition.Supports(RunnerCapability.ExternalConsole);
var offersRelease = card.Definition.Offers(InstallationKind.GitHubRelease);
var isVodka = card.Definition.Id == RunnerIds.Vodka;
```

Each line answers a different question. Sharing an external console says nothing
about how a runner installs or which settings panel it needs.

## Installation, Play and updates

1. **Offer an installation.** The first entry in `InstallationMethods` drives the
   primary Install action and New Setup. Additional entries describe alternate
   ways to install the same profile.
2. **Choose the operation.** [MainWindow.RunnerInstallation.cs](../../src/AmericasLauncher/MainWindow.RunnerInstallation.cs)
   maps a profile and method to actions. A card click can open a menu. Setup must
   await preparation, and an update before Play must report whether launch can proceed.
3. **Resolve the active copy.** Use `RunnerService.InstallationMethodForUpdate`
   for a profile. A linked executable has no managed update. A custom slot can have
   a checkout and an active release side by side. Installing a release selects it.
   A successful source build switches back without deleting the release.
4. **Check a list.** [MainWindow.RunnerUpdates.cs](../../src/AmericasLauncher/MainWindow.RunnerUpdates.cs)
   takes a snapshot of installed cards on the requested page. `UpdateCheckFor`
   chooses the check for each card. Reordering favourites during a request must
   leave the original summary intact.

Vodka uses a published release. Vodka-RDNA builds from a channel or pinned source.
Dedicated downloads use [PageRunnerActions](../../src/AmericasLauncher/MainWindow.PageRunnerActions.cs)
to connect their install, status and process handlers to shared controls.
CNF and LMB have separate package and launch flows.

### Buttons on the card

[MainWindow.RunnerMenu.cs](../../src/AmericasLauncher/MainWindow.RunnerMenu.cs)
holds what every card shares. Extend it before adding a button for one runner.

- **Main button.** Installs until the runner is installed, then plays. The smaller
  Install button is hidden until then and says Reinstall afterwards (`InstallLabel`). Runners built from source keep
  Install / Update or Build there.
  `MainButtonInstalls` lists the exceptions: Review Before Build, a linked copy and
  a custom runner that offers a release as well as source. Shortcuts and Quick Play
  share the click handlers; for CNF and profiles without `PageRunnerActions`,
  only a click on the button itself installs.
- **Menu beside it.** [RunnerMenu](../../src/AmericasLauncher/Controls/RunnerMenu.xaml.cs)
  has Game Settings, Runtime and Create Shortcut. `GameSettingsAction` and
  `RuntimeAction` choose the window; null hides the entry. A dedicated runner sets
  `OpenSettings`, `HasGameSettings` and `OpenRuntime` in its `PageRunnerActions`.
- **Install menus.** Open them with `OpenInstallMenu`, which places the menu at the
  visible button and closes it when another card is selected.
- **Open native launcher.** Shown when [NativeLauncher](../../src/AmericasLauncher/Services/NativeLauncher.cs)
  finds the runner's own launcher beside its executable.

### Connecting an existing copy

Detection and import answer different questions. `DetectableExecutables` can
recognize Bogdy by `victory-amd.exe`. Its `ExistingInstallationKind.None` keeps
it out of `ImportTargets`. An executable link stores the selected file. A folder
install resolves its executable relative to the selected directory. Check both
discovery and import when changing a layout.

## Selection and background work

[RunnerSelectionState](../../src/AmericasLauncher/Services/RunnerSelectionState.cs)
tracks the visible card and the selection to restore. `MainWindow.RunnerView.cs`
updates the shared detail area. Use `_selection.Current` for actions available
to CNF or LMB as well as profiles. `SelectedProfile` can be null on a visible card.

Consider a Vodka-RDNA build that finishes after the player selects Vodka.

- Capture the profile and `_runnerLogs.WriterFor(profile.Id)` when the build starts.
  Late messages still belong to Vodka-RDNA, even if a slot is removed and reused.
- Update the original runner's state. Before rendering a result, check the selected
  card and whether the request still describes the same installation. See
  `CheckSourceChannelUpdatesAsync` for checks on the directory, URL and channel.
- `BindRunnerConsole` changes the log shown in the shared console. A running
  game's `SessionLogBox` stays bound to its session.

## Extending the catalog

- **Move a card.** Change its page in `RunnerRegistry.ListedDefinitions`. Verify
  both lists, favourites and per-page checks. Installation, Play, settings and log
  ownership should follow the card across pages.
- **Add a built-in.** Define the ID and title, register its definition and supply
  any required profile data. Review `QuickPlayCards`, `SteamCards`, existing
  installation support and shortcut options. These lists have different eligibility
  rules. For example, an added custom slot can appear in Steam and is excluded
  from Quick Play.
- **Change shared behavior.** Check the relevant capability, installation method
  or launch option. Keep runner-specific exceptions close to their owner.

Start with `tests/RunnerList` for registration and shortcuts, `tests/RunnerSelection`
and `tests/RunnerLogs` for navigation, and `tests/CustomOrigin` for the active copy.

[RunnerIdentity](../../tests/RunnerIdentity/Program.cs) checks direct comparisons
in launcher code. AL001 flags built-in IDs written as string literals. AL002 flags
runner names compared with a built-in title, including titles read directly from
the catalog. A custom runner can also be called Darner, so both
`card.Title == "Darner"` and `card.Title == BuiltInRunners.Darner.Title` can
select the wrong card. Use `card.Definition.Id == RunnerIds.Darner` for this
decision and `card.Title` for the label.

## Choosing installation folders

Open **Settings > Custom Directories > Manage runner locations**, or choose
**Install location** on a runner card. Select the runner and, where applicable,
its source or release method. Bogdy has separate AMD and NVIDIA locations.
Enter a full folder path or browse to one. Selecting the shared Runners folder
offers the runner-specific folder inside it. For a shared parent with any other
name, select **Selected folder is a shared parent for runners**. Confirm the displayed path to use
it. Saving a location leaves files where they are. Use Move existing to move
an installation. A new installation needs an empty
folder, except that single-file runners can use a game folder.

To install a retired runner such as MiniXS, enable **Show retired runners in Other Runners**
under Custom Directories. The default list retains the 3.6.11 retirement choices.

The location dialog searches available drives and the usual application data
folders in the background. It skips inaccessible, hidden, system and linked
directories and limits search depth. Select a matching result to use it.
A checkout's Git origin and a release's recorded repository help distinguish
builds with identical executable names. Unrecorded copies may still need
manual confirmation. A folder can also be entered directly when search misses it.

Locations are saved per runner and installation method. Existing installations
are left in place. Adopting a copy permits future updates to change its files,
and protects the selected folder from launcher removal. For relocated AMD Bogdy
packages, the launcher adjusts the package script's hardcoded data paths when
needed. Other runners may keep saves or settings in their own data folders.

The configured Runners Folder supplies a separate child for each runner, including
single-file runners. A runner supporting both source and release installs uses
`<runner>/source` and `<runner>/release`; a single-method runner uses `<runner>`.
Existing matching installations at legacy locations
are retained as overrides. Changing the default also retains detected installations
at their previous paths until the player moves or reselects them.

For Bogdy, Suspect, Coroq, Tequila and supported profile installations, **Move existing**
copies the dedicated runner folder to an empty destination, saves the new location
and then removes the original.
Shared saves, linked folders and overlapping runner or game folders are protected.
Other supported runners retain their existing move actions.
Removing an override leaves files where they are and restores the previous
configured or default path. The shared runners directory continues to control
the source and release defaults it controlled previously.

The location resolver is in [RunnerInstallPaths](../../src/AmericasLauncher/Services/RunnerInstallPaths.cs).
When adding a dedicated installer, add its layout and detection markers to
[RunnerLocationCatalog](../../src/AmericasLauncher/Services/RunnerLocationCatalog.cs)
and resolve its installation root through the same service.
