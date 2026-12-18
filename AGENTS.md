# FunSro

This repository contains an automation software (bot) for the game "Silkroad Online".

## Build system

The project is built using `MSBuild`.

- Generic path: `C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe`.
- Debug flags: `/p:Configuration=Debug /p:Platform=x86`
- Release flags: `/p:Configuration=Release /p:Platform=x86`
- Solution to build: `.\FunSro.sln`

- Use `.\build.ps1` to take builds.
- For execution policy issues use with `powershell.exe -ExecutionPolicy Bypass .\build.ps1`

- There are arguments that can be passed to the build script, `-Clean` for a clean build, `-Configuration` for the intended build configuration and `-DoNotStart` for not starting the main application.
- If you fail to make a build ask the user to build it. Check the `.\build.log` for any errors after user confirms the build.

## Instructions

- Never edit `.sln`, `.csproj`, `.Designer.cs` and other auto-generated files without explicit confirmation from the user.
- Never use `dotnet` for builds. Only for package management purposes via `dotnet restore`, `dotnet add` etc.

## Project information

Project has a modular structure.

| Name             | Directory                        | Description                                                          |
| ---------------- | -------------------------------- | -------------------------------------------------------------------- |
| `FunSro`          | `.\Application\FunSro`            | Main application                                                     |
| `Alchemy`        | `.\Botbases\FunSro.Alchemy`       | Handles in-game alchemy tasks                                        |
| `Lure`           | `.\Botbases\FunSro.Lure`          | Manages luring monsters                                              |
| `Trade`          | `.\Botbases\FunSro.Trade`         | Automates trading activities                                         |
| `Training`       | `.\Botbases\FunSro.Training`      | Default botbase, controls the character's training area and behavior |
| `Languages`      | `.\Dependencies\Languages`       | Translations                                                         |
| `Scripts`        | `.\Dependencies\Scripts`         | Contains the scripts used for townloops                              |
| `Docs`           | `.\docs`                         | Documentation for the bot that is hosted via `github.io`             |
| `Core`           | `.\Library\FunSro.Core`           | Core functionalities of the bot                                      |
| `FileSystem`     | `.\Library\FunSro.FileSystem`     | Manages file system operations                                       |
| `Loader.Library` | `.\Library\FunSro.Loader.Library` | A C++ library for loading the bot (x86)                              |
| `NavMeshApi`     | `.\Library\FunSro.NavMeshApi`     | Provides navigation mesh functionalities                             |
| `Chat`           | `.\Plugins\FunSro.Chat`           | Manages in-game chat                                                 |
| `CommandCenter`  | `.\Plugins\FunSro.CommandCenter`  | A central command center for the bot                                 |
| `General`        | `.\Plugins\FunSro.General`        | General purpose functionalities                                      |
| `Inventory`      | `.\Plugins\FunSro.Inventory`      | Manages the character's inventory                                    |
| `Items`          | `.\Plugins\FunSro.Items`          | Handles item-related operations                                      |
| `Log`            | `.\Plugins\FunSro.Log`            | Provides logging capabilities                                        |
| `Map`            | `.\Plugins\FunSro.Map`            | Displays the in-game map and related information                     |
| `Party`          | `.\Plugins\FunSro.Party`          | Manages party-related activities                                     |
| `Protection`     | `.\Plugins\FunSro.Protection`     | Implements protection mechanisms                                     |
| `Quest`          | `.\Plugins\FunSro.Quest`          | Automates questing                                                   |
| `ServerInfo`     | `.\Plugins\FunSro.ServerInfo`     | Retrieves and displays server information                            |
| `Skills`         | `.\Plugins\FunSro.Skills`         | Manages character skills                                             |
| `Statistics`     | `.\Plugins\FunSro.Statistics`     | Collects and displays statistics                                     |
| `SDUI`           | `.\SDUI`                         | User interface library                                               |

UI is handled by the submodule `.\SDUI`. If you encounter any issues where it doesn't exist, the build script should automatically resolve it.

### Build structure

| Name        | Directory           | Description                                                         |
| ----------- | ------------------- | ------------------------------------------------------------------- |
| `FunSro.exe` | `.\Build\FunSro.exe` | Main application executable                                         |
| `Data`      | `.\Build\Data`      | Where dependencies, botbases, plugins, townscripts etc. goes        |
| `User`      | `.\Build\User`      | Autologin info, user configs and available profiles                 |
| `Logs`      | `.\Build\User\Logs` | Logs for each character and environment stored in a ISO dated file. |

## R5 release and zero-regression policy

The complete, always-on rules live in [.qoder/rules/funsro-r5-zero-regression.md](.qoder/rules/funsro-r5-zero-regression.md). The essentials:

- The authoritative installation is `dist\FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5`; published revisions are immutable and must never be rebuilt or edited in place.
- Product and identifiers stay `FunSRO`/`FunSro`. Never rename to TNBot, RSBot or an engine name, and do not start an R6 line without explicit authorization.
- Never overwrite the DLLs of a running installation, never copy a partial set of DLLs by hand, and never modify `User\` profiles or settings during packaging.
- `Build\Data\Languages` and `Build\Data\Scripts` are tracked source data. They must exist before a build, survive a clean build, and be present in the staged package. A missing language or script file is a release failure.
- Never replace a missing resource with a placeholder and never swallow the exception that reports it.
- `tools\ReleaseValidation.ps1` is a mandatory gate. Missing resources, incompatible DLLs, metadata mismatches or a changed `User\` baseline mean NO DEPLOYMENT.
- `NOT_TESTED` is not a pass. Plugin initialization is not GUI startup, and unit tests are not live game behaviour. Report unverified items honestly.
- Relog is never a navigation obstacle recovery strategy. Local obstacle recovery stays bounded, cancelable and region-aware.
- Deploy only through `tools\funsro\New-Release.ps1`, using a frozen, manifest-verified complete payload after real .NET 8 x86 GUI, language, plugin and resource acceptance, with an exact verified rollback of the current installation.
- Every pending native action must have bounded, owner-safe, character/session-aware lifecycle handling. A timeout is not server completion; reconcile authoritative state before releasing admission.
- One optional subsystem must not indefinitely deadlock all Training. Suspend only the affected pet automation in memory when safe; never silently alter saved AutoSummon settings.
- No stale request may block a new session after authoritative reconciliation; retain late-response correlation debt when identity-free packets could corrupt newer requests.
- Never duplicate revive or summon while an earlier outcome is uncertain, consume protected revival items speculatively, or use a Training restart loop instead of resolving action ownership.
- Pet or navigation failures must not trigger relog loops. Preserve independently confirmed NativeActionStuck protections.
- Tests must assert real admission/scheduling, state transitions, packet counts, cancellation and late-response ownership; compilation and absence of exceptions are not acceptance.
- Installed `release.json` determines the current maintenance revision. Preserve maintenance-41 as an immutable rollback baseline for the explicitly authorized maintenance-42 deployment to the same R5 directory.

