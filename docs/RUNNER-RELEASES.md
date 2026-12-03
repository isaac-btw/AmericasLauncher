# Runner releases, pins and rollback

Open **Versions / Rollback** on the Foxhound page, **Install → Versions / Install** on the Darner page, or **Versions / Install** for Leila. The existing update-check and older-version actions open the same manager. Quick Play uses it for binary runners too.

## Channels and selected versions

- **Stable** is the default for GitHub release runners. Only published, non-draft releases explicitly marked `prerelease: false` are included.
- **Experimental** includes stable releases and published pre-releases. Every version is labelled; the first pre-release installation requires a warning acknowledgement, saved separately for that runner.
- The manager shows the installed version, latest stable, latest experimental and a dropdown of supported releases. **Upstream changelog** opens the selected release's notes.
- Choosing a channel or version does not install anything. Click **Install selected version** to install, reinstall, upgrade or downgrade explicitly.
- **Pin selected version** persists that tag. Another tag cannot be installed until you unpin or explicitly change the pin. **Unpin / resume updates** restores normal selection; it does not download anything.
- Pinning an older release does not install it: select it, pin if desired, then install. A pin that is unavailable upstream or excluded by the current channel remains in effect; it is never silently replaced.

Release publication timestamps determine order, with API order preserved for equal timestamps. Tags are opaque strings: date tags and other non-semver formats work. Missing draft/prerelease/publication metadata excludes the release instead of guessing its stability. Lists are paginated; a failed page fails the whole refresh. Failed refreshes clear installation choices, but local rollback remains available.

Foxhound v0.8.2 stays the stable choice when v0.8.3 is marked as a pre-release. To try v0.8.3, select Experimental and acknowledge the warning. Afterwards use Rollback, or select and install v0.8.2. Changing back to Stable alone never downgrades an installation.

## Mutable assets

The installation record stores the release ID, tag, asset ID, asset size, update timestamp, upstream digest when supplied, and the locally calculated SHA-256. A changed ID, size, timestamp or digest under the same tag is displayed as an updated artifact, not a new release. Installing it requires an explicit action and confirmation, including when that version is pinned. Pinning a tag permits an explicitly requested replacement of its artifact; it never triggers one automatically.

Metadata is refreshed immediately before download. SHA-256 is checked against the upstream digest when supplied. Unsupported or malformed digests fail the installation. Without a digest the launcher validates length, archive structure and executable headers and records a local hash, but explicitly reports that upstream cryptographic verification is unavailable. Size and timestamps are change signals, not cryptographic proof. The authoritative Leila v1.0.0 checksum already shipped by the launcher remains enforced.

Existing tag-only installations keep their tags, but their artifact identity is reported as unknown. The launcher cannot retrospectively identify which revision of a mutable ZIP was installed; an explicit reinstall records metadata for future comparisons.

## Installation and recovery

1. Download into a unique staging directory, outside the active installation.
2. Check size, optional authoritative SHA-256, archive paths and required PE executables.
3. Snapshot only the known distribution files and verify the prepared snapshot.
4. Persist a recovery journal before replacing any active files.
5. Replace files atomically, one file at a time, then atomically commit the installation record.
6. On failure, restore the previous files. If recovery is blocked by a locked file or disk error, retain the journal and block launching through the launcher until recovery succeeds.

This is a recoverable file transaction, not an atomic directory swap. Recovery runs before the launcher resolves the executable for Play, and when version management opens. A process-interruption test exercises the recovery path. Close the runner and game first; the launcher checks the paths of matching processes and does not kill them. Do not start binaries outside the launcher during installation or recovery. Sudden power loss, faulty storage and arbitrary external filesystem edits cannot be fully guaranteed against.

**Rollback** restores the previous binaries locally, without an upstream download, and pins their version. If the previous version is unknown, it uses an explicit `legacy-unknown` pin until you unpin. Rollback itself is transactional; the replaced current binaries become the next rollback point. A missing required file or corrupt backup prevents rollback before active files are modified.

Only these files belong to binary transactions:

| Runner | Managed files |
| --- | --- |
| Foxhound | `Foxhound.exe`, `victory.exe`, `LICENSE`, `README.txt`, `THIRD_PARTY_NOTICES.md` |
| Leila | `leila.exe` |
| Darner | `darner.exe`, legacy `victory.exe` |

Foxhound ZIPs may be flat or contain one wrapper directory. Unexpected additional files or layouts are rejected for review, rather than silently dropping dependencies or overwriting potential user data. Executables are structurally checked, never run during validation. No upstream runner code is changed.

**Saves, game files, configuration, profiles, mods and shader caches are not backed up or restored by rollback.** Current user data stays current. This includes `%LOCALAPPDATA%\foxhound`, `%LOCALAPPDATA%\victory`, and data next to Darner or Leila. Files outside the explicit distribution list are never removed. Installation folders containing junctions or symlinks are rejected by the transaction layer.

Newer runners can migrate configuration, title profiles or caches in ways older binaries do not understand. The launcher cannot detect every upstream data-format change, and does not reverse those migrations. The confirmation explains this limitation; consult upstream notes and keep separate personal backups before experimenting. Foxhound v0.8.3's notes specifically describe a changed title-profile role and shader translation. Retaining those files does not establish compatibility with v0.8.2.

## Settings and migration

`config.json` remains in `%LOCALAPPDATA%\AmericasLauncher`. The additive `RunnerReleases` dictionary stores independent channel, pinned tag and warning acknowledgement by runner ID. Old settings need no conversion. Existing game paths, source build revisions and launcher self-update settings keep their meaning. Configuration writes now use a flushed temporary file and atomic replacement.

Binary state, recovery journals, staging and retained snapshots live under `%LOCALAPPDATA%\AmericasLauncher\runner-releases\<runner-id>\<installation-path-hash>`. History is separate for different installation folders. Complete snapshots are integrity-checked with local SHA-256. Old snapshots are retained conservatively; automatic pruning and a backup-storage UI are not included. Do not delete this directory while a transaction is pending. Successful downloads clean their staging directories; an interrupted process may leave unused staging/snapshot files.

Darner retains the nvidia settings identity and chosen game folder. The launcher reads link-for-darner/link.txt via the GitHub contents API and sorts tags by their numeric components, newest first. The manifest supplies a tag and direct URL without release classification or artifact identity. Darner therefore shows no channel selector and cannot identify same-tag replacements from manifest metadata. Rollback restores the recorded executable name, including victory.exe for a legacy installation. Codefloe hosts the upstream project.

Source runners continue their existing Git fetch/build workflow. `RunnerService` compares Git revisions; release tags do not establish which binary a local toolchain produced. XCL, ReVIctory and custom source builds therefore do not expose binary-release channels, pins or transactional rollback. Their build/cache behavior is unchanged.

## Architecture assessment

Audited upstream commit: `c54dde926fe45e4adedbaedc246931cf6ae3e43a` (Windows WPF, .NET 8).

- `Data/runners.json` configures source recipes; `RunnerService` clones/fetches, resets to the tracking branch and builds locally. `InstalledVersions` stores source build hashes; source directories can be relocated.
- Binary paths were separate `MainWindow` partials: Foxhound's GitHub `/releases/latest` ZIP installer deleted the active folder before extraction; Leila enumerated GitHub releases but excluded only drafts; Darner used the launcher-maintained link.txt manifest and the darner.exe filename. Each stored only its release tag in `AppConfig`.
- The implementation consolidates binary management in `MainWindow.RunnerReleases.cs`, leaving source builds and launcher self-updates separate. `RunnerReleaseCatalog` discovers/classifies releases, `ReleaseSelection` handles policy and identity, `RunnerArtifactValidator` prepares downloads, and `RunnerInstallation` snapshots/activates/recovers files.
- [Issue #86](https://github.com/isaac-btw/AmericasLauncher/issues/86) was closed after older-version selection was added for Nvidia-VIctory. This work extends that behavior instead of adding a competing picker. Related [PR #123](https://github.com/isaac-btw/AmericasLauncher/pull/123), covering the Darner executable rename, was closed unmerged; no equivalent open PR was found during the audit.
- The motivating [Foxhound v0.8.3 release](https://github.com/readmet3xt-lab/foxhound/releases/tag/v0.8.3) explicitly has `prerelease: true` and describes a replacement download containing launcher 0.8.3.3. Stability is read from the API, not inferred from that prose or tag.

The repository contains no CONTRIBUTING, AGENTS, CODEOWNERS or PR template. Its active [Main protection ruleset](https://github.com/isaac-btw/AmericasLauncher/rules/28092547) requires PRs, disallows force-push/deletion, and includes code-quality/CodeQL requirements. Existing CI builds/publishes Windows .NET 8; this change adds the deterministic test command to PR CI. GitHub-hosted checks must still run after publication.

## Verification

From the repository root with .NET 8 SDK:

```powershell
dotnet run --project tests/RunnerReleases -c Release
dotnet build src/AmericasLauncher/AmericasLauncher.csproj -c Release -warnaserror
dotnet publish src/AmericasLauncher/AmericasLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The dependency-free test executable uses mocked HTTP responses and temporary directories. It covers release filtering and ordering, independent persistent policies and pins, mutable assets, metadata/API failures, validation, transactional failures, interruption/restart recovery, data preservation, settings migration, Darner's rename, and exclusion of source runners from binary controls. It does not execute runner binaries or alter real game installations.

Before merging, manually check the manager at normal and high DPI, keyboard navigation, the first experimental warning, and a real installation/rollback in a disposable runner folder. Automated file tests cannot establish rendering or upstream runtime/data-format compatibility.
