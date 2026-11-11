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
