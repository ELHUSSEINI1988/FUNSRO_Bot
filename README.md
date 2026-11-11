# FunSRO Bot

FunSRO Bot is a local Silkroad Online automation client — a client-attached bot written in C# that
launches your own `sro_client.exe`, injects a native loader and drives the character through the
game's own protocol.

It derives from the FunSRO Bot fork of [RSBot](https://github.com/SDClowen/RSBot). The assembly,
namespace and plugin names are `FunSro.*`; files and settings written by earlier builds are migrated
automatically on first start. The visible product is **FunSRO Bot**. Upstream authorship is preserved
under the AGPL-3.0 (see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).

> **Silkroad Online** and its client files belong to their respective owners. This project ships no
> game data; it reads the archives of a client you install and own. Automation may violate the terms
> of service of the server you play on — that is your decision and your responsibility.

---

## Status of this fork

This is a **local, offline-first derivative**, not an upstream mirror:

- **Online updates are disabled.** The update menu and start-up check return without opening a
  socket, and no feed is configured. Updates are applied from a local, signed package by a separate
  maintenance run — see [SECURITY.md](SECURITY.md#updates).
- The shipped `profiles/ExpBase/ExpBase.rs` template starts in offline mode with automated login and
  `StartBot` turned off; it contains no credentials and no local paths. Combat is started by the
  user, on purpose.
- The trained baseline is the `ExpBase` profile (`Rigid` client, iSRO-R v234 reference data). Other
  client types exist in the code but are not accepted for this baseline.
- There are **three version numbers** (`version`, `productVersion`, `buildVersion`) and a
  configuration schema version. Read [docs/VERSIONING.md](docs/VERSIONING.md) before changing
  `version.json`.

---

## Features

- **Client attached** — starts `sro_client.exe`, injects `Client.Library.dll` and proxies the game
  traffic on loopback. No separate client protocol implementation is needed.
- **Modular** — plugins and botbases are discovered from `Data/Plugins` and `Data/Bots`:
  training, alchemy, lure, trade, party, quest, skills, inventory, items, map, statistics,
  protection, chat, command center, server info.
- **Per-character configuration** — each profile keeps its own settings, player configuration,
  account store and logs.
- **Multiple instances** — `--instance <name>` isolates the configuration directory and takes a
  lock so two instances cannot share one profile.
- **Evidence-based recovery** — login recovery, movement verification and item use are confirmed by
  server packets, never by timers or interpolated positions. See
  [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
- **Protected credentials** — saved accounts are encrypted with Windows DPAPI; see
  [SECURITY.md](SECURITY.md#account-store-autologindata).

---

## Requirements

| | |
|---|---|
| OS | Windows 10 or 11, 64-bit |
| Runtime | **.NET 8 Desktop Runtime (x86)** for the framework-dependent release. Not needed for a self-contained build. |
| Game | A legally owned, compatible `sro_client.exe` and its PK2 archives |
| Build only | Visual Studio 2022/2026 with **Desktop development with C++**, .NET 8 SDK |

The process and the injected loader are **32-bit**. Never switch the platform to x64.

---

## Quick start

1. Get a release folder (see [Build](#build)) and copy it somewhere you can write to.
2. Run **`FunSRO Bot.exe`** (or `FunSro.exe`, which remains a compatibility alias).
3. Select your `sro_client.exe` when asked.
4. Pick a profile, configure server and character, then start the client.
5. Start a botbase (for example **Training**) from the bot tab.

From this checkout the same thing is wrapped for you:

```powershell
# Build, then start one instance in offline mode
powershell -ExecutionPolicy Bypass -File .\build.ps1 -DoNotStart -Configuration Release
powershell -ExecutionPolicy Bypass -File .\Start-FunSRO.ps1

# Start the same instance and launch the game client
powershell -ExecutionPolicy Bypass -File .\Start-FunSRO.ps1 -Online
```

### Several characters

```powershell
Start-FunSRO.ps1 -Instance TN_Character_A
Start-FunSRO.ps1 -Instance TN_Character_B
```

Each instance gets its own directory under `Instances\<name>\` (profile, player configuration,
`autologin.data`, logs). The application files are shared. The profile is locked while an instance
is running, so the same instance cannot be started twice.

---

## Build

```powershell
# Debug, Full edition, and start the app afterwards
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Release, both editions, without starting
powershell -ExecutionPolicy Bypass -File .\build.ps1 -DoNotStart -Configuration Release
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Edition Lite -DoNotStart -Configuration Release

# Clean rebuild (keeps Build\User, Data\Languages and Data\Scripts)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Clean -DoNotStart -Configuration Release
```

- `Full` includes the Item Mall; `Lite` compiles it out (`#if !LITE`). Switching editions forces a
  rebuild because the constant is not an MSBuild input.
- Output goes to `Build/`; `Build/Data` is where plugins and botbases are copied.
- `build.ps1` refuses to run without `version.json` and passes its values to MSBuild, so no project
  file hard-codes a version.

### Package a release

```powershell
# Framework-dependent product folder + source snapshot + manifest + release.json
powershell -ExecutionPolicy Bypass -File .\tools\funsro\New-Release.ps1

# Reproducible package from the tracked tree of an exact commit
powershell -ExecutionPolicy Bypass -File .\tools\funsro\New-Release.ps1 -FromCommit 36e5f87

# Upstream self-contained single-file packaging (needs .NET 8 SDK, produces dist\)
powershell -ExecutionPolicy Bypass -File .\tools\Build-SingleExe.ps1
```

Every package records `sourceCommit`, `sourceBranch`, `sourceDirty` and `packagedAtUtc` in
`release.json` and prints the commit in `README-FunSRO.txt`; verify a package with
`tools\funsro\Test-Release.ps1`.

Details, parameters and troubleshooting: [docs/BUILD.md](docs/BUILD.md).
Packaging and multi-instance behaviour: [docs/DEPLOY.md](docs/DEPLOY.md) and
[docs/MULTI_INSTANCE.md](docs/MULTI_INSTANCE.md).

> `docs/UPDATER.md` describes the **upstream** auto-updater. It is not connected in this fork; the
> local update model is documented in [docs/funsro/UPDATE_ARCHITECTURE.md](docs/funsro/UPDATE_ARCHITECTURE.md).

---

## Tests and verification

Run these before a pull request:

```powershell
# Unit tests (x86 is required: FunSro.Core is a 32-bit assembly)
dotnet test tests\FunSro.Tests\FunSro.Tests.csproj -a x86

# The application layout, instance isolation, updater and source encoding
powershell -ExecutionPolicy Bypass -File tools\phase6\Test-BuildOutput.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-Instances.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-UpdateFlow.ps1
powershell -ExecutionPolicy Bypass -File tools\phase7\Test-SourceEncoding.ps1

# Full offline acceptance against a game client directory
powershell -ExecutionPolicy Bypass -File tools\funsro\Test-Offline.ps1 -GameDirectory 'D:\YourClient'
```

`tests/FunSro.Tests` is deliberately **not** part of `FunSro.sln`: it produces no shipping artifact and
references projects that are Windows-only and x86. It covers the pure fork logic (policies, evidence
rules, version ordering, DPAPI wrapper, update-store guards).

---

## Repository layout

| Path | Description |
|---|---|
| `Application/FunSro` | Main application (WinForms), update coordinator, maintenance host |
| `Botbases/` | `Training`, `Alchemy`, `Lure`, `Trade` |
| `Plugins/` | Chat, command center, general, inventory, items, log, map, party, protection, quest, server info, skills, statistics |
| `Library/FunSro.Core` | Engine: network, packets, game objects, configuration, fork services |
| `Library/FunSro.FileSystem` | PK2 archive access and the single Blowfish implementation |
| `Library/FunSro.NavMeshApi` | Navigation mesh |
| `Library/FunSro.Loader.Library` | Native x86 loader, injected as `Client.Library.dll` |
| `SDUI` | Vendored UI toolkit |
| `Dependencies/` | Runtime data copied into `Build/Data` (languages, scripts, …) |
| `profiles/ExpBase` | Credential-free acceptance profile |
| `tests/FunSro.Tests` | xUnit tests for the fork logic (not in the solution) |
| `tools/` | Build, packaging, probes and verification scripts |
| `docs/` | Build, architecture, versioning, deployment and acceptance documentation |
| `Build/` | Build output (ignored; `Build/Data/Languages` and `Build/Data/Scripts` are tracked data) |

---

## Versioning

`version.json` is the only source of truth:

| Field | Meaning |
|---|---|
| `version` | Numeric `major.minor.patch`; release tag and assembly version |
| `productVersion` | SemVer shown to users and used for update ordering |
| `buildVersion` | Four-part Windows file version |
| `configurationSchemaVersion` | Layout of the user configuration |

See [docs/VERSIONING.md](docs/VERSIONING.md) for when to bump which number.

---

## Security

Read [SECURITY.md](SECURITY.md) before shipping a build or handling a report.

- Account passwords are encrypted with Windows DPAPI, tied to the current Windows account and
  machine. Copying a profile to another PC loses the saved accounts (by design).
- Profile files (`.rs`) and logs are plain text: private, but not secret-bearing.
- The update path verifies an RSA-PSS signature and per-file SHA-256 hashes, refuses elevation,
  refuses running bots and refuses path traversal before extracting anything.
- Do not publish `User/`, `Instances/`, `Logs/` or `autologin.data`. They are Git-ignored for a
  reason.

---

## Contributing

- Work on a branch (`feat/<topic>`, `fix/<topic>`, `chore/<topic>`), never directly on `main`.
- Do not edit `FunSro.sln`, `*.csproj`, `*.Designer.cs` or `*.resx` for a normal change; they define
  the shipping layout and need their own review.
- Keep both editions building and keep the checks in [Tests and verification](#tests-and-verification)
  green. `.github/workflows/ci.yml` runs them on every pull request.

---

## Documentation

| Document | Content |
|---|---|
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Process model, packet flow, bot loop, where to add code |
| [docs/VERSIONING.md](docs/VERSIONING.md) | The three version numbers and release tagging |
| [docs/BUILD.md](docs/BUILD.md) | Build and verification details |
| [docs/DEPLOY.md](docs/DEPLOY.md) | Packaging and distribution |
| [docs/MULTI_INSTANCE.md](docs/MULTI_INSTANCE.md) | Running several characters |
| [docs/funsro/PRODUCT_BASELINE.md](docs/funsro/PRODUCT_BASELINE.md) | Accepted product baseline |
| [docs/funsro/USER_GUIDE_AR.md](docs/funsro/USER_GUIDE_AR.md) | Arabic user guide |
| [docs/DEVELOPMENT_CHECKPOINT.md](docs/DEVELOPMENT_CHECKPOINT.md) | Chronological engineering log |
| [CHANGELOG.md](CHANGELOG.md) | What changed in this fork |
| [SECURITY.md](SECURITY.md) | Credential storage, updates and disclosure |

---

## License

GNU Affero General Public License v3.0 — see [LICENSE](LICENSE). Third-party components and their
licences are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
