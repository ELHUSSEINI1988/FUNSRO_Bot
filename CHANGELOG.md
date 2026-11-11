# Changelog

All notable changes to this fork. Format follows [Keep a Changelog](https://keepachangelog.com/),
and the product version follows SemVer as described in [docs/VERSIONING.md](docs/VERSIONING.md).

---

## [Unreleased] — Continuous recovery workstream

The parallel movement/recovery workstream is part of this build.

### Added

- **Continuous training recovery** — a Patrol whose stop evidence never arrives now enters bounded
  same-session resynchronization with movement and Training paused. A late qualifying stop settles
  the pending request; an expired wait can request the existing owned-client recovery once. Every
  path stays under the existing Return, reconnect, ownership, pending-action and Stop guards, and a
  manual Stop cancels the automatic recovery.
- **Resource admission gate** — training resource use starts closed until the movement gate passes,
  the inventory subscriber rechecks admission at packet reservation, and automatic Return scroll
  submission shares the same gate.
- **Owned-client visibility** — `FunSro.General.HideOnStartClient` now applies, verifies and restores
  the real window, including delayed or recreated windows. `ClientManager` validates the owned
  process and window identity, so a foreign window can never be hidden or restored.
- **Probes and audits** — continuous obstacle, local obstacle, navigation link, Patrol correction,
  owned-client visibility (`InstanceProbe client-visibility`, 7/7) and the integrated movement audit.

### Verified

- Release build 0 errors, 122/122 unit tests, 85/85 offline engine checks, movement compatibility 24,
  daily unified recovery 11/11, owned-client visibility 7/7.

---

## [Unreleased] — Rename to FunSro

Every identifier, assembly, project, folder, language pack and document now uses the `FunSro` name.
Existing installations keep working: the old name survives only in the migration code and in the
upstream attribution notice.

### Changed

- **Solution, projects and folders** — `FunSro.sln`, `Application/FunSro`, `Library/FunSro.Core`,
  `Library/FunSro.FileSystem`, `Library/FunSro.Loader.Library`, `Library/FunSro.NavMeshApi`, the
  updater, all 13 plugins, all 4 botbases and `tests/FunSro.Tests`.
- **Assemblies and executable** — `FunSro.exe`, `FunSro.Core.dll`, `FunSro.Updater.exe`,
  `FunSro.<Plugin>.dll`, `FunSro.<Botbase>.dll`. The plugin and botbase `Name` values are `FunSro.*`,
  so `Data/Plugins`, `Data/Bots` and `Data/Languages` contain `FunSro.*` folders.
- **Native loader** — the temporary payload is `FunSro_<pid>.tmp`; `Client.Library.dll` keeps its
  neutral name so the injected module path does not change.
- **Environment variables** — `FUNSRO_HOME`, `FUNSRO_MODE` and `FUNSRO_LAUNCHER`. The previous
  `TNBOT_*` names are still read as a fallback.
- **Tooling and documentation** — build scripts, CI workflows, release packaging scripts,
  `AGENTS.md`, `README.md`, `SECURITY.md`, `docs/` and the language `.rsl` folders.

### Added

- **Automatic settings migration** — `Config` rewrites keys written by the old builds on load:
  `TNBot.<name>` becomes `FunSro.<name>`, and the plugin and botbase names in
  `FunSro.BotName` / `FunSro.DisabledPlugins` are renamed with it. The original file is kept once as
  `<file>.legacy-backup`; a read-only file is left in place and migrated in memory.
- **Regression tests** — `tests/FunSro.Tests/ConfigMigrationTests.cs` covers the key rename, value
  rename, the explicit-new-key-wins rule, the backup file and the legacy environment fallback.
- **Configuration directory permissions** — on first start the user directory stops inheriting the
  permissions of its parent and is restricted to the current account, `SYSTEM` and the local
  administrators. The change is applied on the target machine (never baked into the package), is
  idempotent, preserves hand-made rules and is skipped for network shares and non-NTFS paths.
  `tests/FunSro.Tests/UserDirectorySecurityTests.cs` covers it.
- **Release provenance** — `release.json` now records `sourceCommit`, `sourceBranch`,
  `sourceDirty` and `packagedAtUtc`, `README-FunSRO.txt` prints the commit, and
  `New-Release.ps1 -FromCommit <rev>` packages the tracked tree of an exact commit for reproducible
  releases.
- **Documentation in the package** — `SECURITY.md`, `CHANGELOG.md` and `docs/USER_GUIDE_AR.md` now
  ship with the release next to `LICENSE` and `THIRD_PARTY_NOTICES.md`.

### Fixed

- Upstream attribution no longer points at a repository name that does not exist; the lineage is
  documented in `THIRD_PARTY_NOTICES.md`.

---

## [Unreleased] — 2026-11-10 hardening pass

No gameplay behaviour changes; every item is storage, release or maintenance hygiene.

### Security

- **Account store is encrypted with Windows DPAPI.** `autologin.data` is now
  `FSP1 || CryptProtectData(JSON, entropy = "FunSRO.Bot/AccountStore/v1")` instead of default-key
  Blowfish. Legacy files are still readable and are rewritten on first successful load. New
  `SecretProtector` (`Library/FunSro.Core/Components/SecretProtector.cs`) is the only writer.
- **Client signature patches no longer come from the internet.** `ClientManager` used to download
  `client-signatures.cfg` from a third-party GitHub repository on every client start, which let that
  repository decide which bytes were written into the game process. The reviewed list is now built
  in, and an optional `client-signatures.cfg` next to `FunSro.exe` overrides it. Offline starts of
  signature-patched clients no longer fail.
- **Account saves are atomic.** Written to `autologin.data.tmp` and moved over the original, so an
  interrupted write cannot truncate the store. Corrupt or foreign-account files now log a specific
  error instead of a generic parse failure and are not overwritten.

### Changed

- **One Blowfish implementation.** `FunSro.Core.Network.Protocol.Blowfish` is now a thin subclass of
  `FunSro.FileSystem.PackFile.Cryptography.Blowfish` (1 237 duplicated lines removed). All 20+ call
  sites are unchanged.
- **Action admission extracted.** The single-action state and evidence rules moved from
  `PacketManager` into `Network/ActionAdmission.cs`. `PacketManager` keeps every public and internal
  member as a forwarder, including the ones the phase8 probes reach by reflection, so this is a
  behaviour-preserving refactor.
- **`AttackBundle` de-duplicated.** The two identical "cancel, deselect, clear" blocks and the
  inline target-change cancellation became `DeselectCurrentTarget()` and
  `CancelOwnedActionForTargetChange(...)`.
- **Documentation rewritten** around the actual fork behaviour: `README.md`, new `SECURITY.md`, new
  `docs/ARCHITECTURE.md`, new `docs/VERSIONING.md`, and `docs/BUILD.md` no longer refers to a
  developer path that does not exist in this checkout (`E:\DeepSeek\...`).

### Added

- **`tests/FunSro.Tests`** — xUnit project (108 tests) for the pure fork logic: `SecretProtector`,
  `ProductReleaseVersion`, `LoginRecoveryPolicy`, `BoundedTrainingPolicy`, `WaypointProgress` /
  `WaypointPositions`, `ItemUseEvidence` and the `FunSroUpdateStore` guards. It is intentionally not
  part of `FunSro.sln`; run it with
  `dotnet test tests\FunSro.Tests\FunSro.Tests.csproj -a x86` (x86 because `FunSro.Core` is 32-bit).
- **CI runs the unit tests and offline acceptance.** `.github/workflows/ci.yml` now also runs the
  test project and `tools/funsro/Test-Offline.ps1`, and its actions are pinned by commit SHA instead
  of a movable major tag.

- **`tools/funsro/Organize-Workspace.ps1`** keeps the checkout usable: it moves superseded
  `artifacts\` and `dist\` output to an archive folder outside the repository, prunes `bin\`/`obj\`
  and writes a CSV inventory of every moved entry. It prints the plan and changes nothing unless
  `-Apply` is passed.

### Fixed

- `Accounts.Load` handles a `null` result from the legacy decoder (length not divisible by 8)
  instead of throwing a `NullReferenceException` inside the generic handler.
- **A clean checkout of this branch compiles.** `PacketManager` fences training-movement
  submissions through `AwaitCallback.TrainingMovementOwner`, and the property itself had been left
  out of the commit, so only a working tree that also carried the uncommitted movement work built.
- **Release scripts stay pure ASCII.** `New-Release.ps1` embedded a UTF-8 em dash in the generated
  `README-FunSRO.txt`; Windows PowerShell 5.1 reads a BOM-less script with the ANSI code page, so the
  dash shipped as mojibake. `Test-SourceEncoding.ps1` now also rejects BOM-less scripts that contain
  non-ASCII bytes, which catches this class of defect before packaging.

---

## [0.1.0-beta.3] — 2026-10-28

First isolated FunSRO product baseline. Upstream engine version 2.11.1 is retained.

### Added

- **FunSRO product identity** with the internal `FunSro.*` names kept for plugin compatibility:
  product name, icon, edition marker (`Directory.Build.props`), three-field version source
  (`version.json`) and the `Start-FunSRO.ps1` / `Start-FunSRO-Update.ps1` launchers.
- **Arabic localization** and the Arabic user guide (`docs/funsro/USER_GUIDE_AR.md`).
- **Maintenance host** for local, signed updates: `FunSroUpdateStore` verifies an RSA-PSS manifest,
  per-file SHA-256 hashes, channel/product/schema compatibility and refuses elevation, running bots,
  reparse points and path traversal. Network updates stay intentionally disabled.
- **Recovery and evidence services in `FunSro.Core`**: `LoginRecoveryPolicy`, `ItemUseEvidence`,
  `WaypointProgress` / `WaypointPositions`, `ProductReleaseVersion`.
- **Bounded training** in `FunSro.Training`: `BoundedTrainingPolicy` (allowed monster, confirmed
  kills, deadline, HP/MP floors, first-combat proof) and `TrainingTrialGuard`.
- **World navigation and obstacle recovery**, including server-confirmed stop/arrival evidence and
  confirmed-approach tracking instead of interpolated positions.
- **Plugin work**: login recovery, automatic supply loop, fellow-pet safety and statistics fixes.
- **Offline tooling**: `tools/funsro/Test-Offline.ps1`, release audit and navigation export probes
  under `tools/phase8/InstanceProbe`.
- **Acceptance documentation**: `docs/funsro/PRODUCT_BASELINE.md`, the dated evidence files under
  `docs/funsro/`, `docs/DEVELOPMENT_CHECKPOINT.md` and `docs/FINAL_RELEASE_ACCEPTANCE_2.11.1.md`.
- **`Dependencies/` is tracked** because `FunSro.csproj` copies it into `Build/Data`; generated
  `output/` and the duplicate brand-kit folder are ignored.

### Changed

- Version values now come from `version.json` through `build.ps1`; the project files no longer
  hard-code them.
- `build.ps1` writes `Build\.edition` and forces a rebuild when the edition changes.

### Known limitations

- Automatic combat was not re-validated in this branch; the shipped `ExpBase` profile starts with
  `StartBot` off.
- Online updates are disabled; the legacy `docs/UPDATER.md` describes upstream behaviour only.
- `docs/release.yml` tags must equal `v$version` (numeric), not `productVersion`; see
  [docs/VERSIONING.md](docs/VERSIONING.md).

---

Older history belongs to upstream FunSro/RSBot and is not reproduced here.
