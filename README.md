# TNBot

TNBot is a Silkroad Online bot — a client-attached automation framework written in C#.
It is a derivative of [RSBot](https://github.com/SDClowen/RSBot) (SDClowen) and continues as an
independent fork with a single-file distribution, per-instance configuration and a built-in updater.

> **Silkroad Online** and its client files are property of their respective owners. This project does
> not ship any game data; it reads the archives of a client that the user installs separately.

---

## Features

- **Client attached**: the bot launches `sro_client.exe`, injects `Client.Library.dll` and works with
  the game traffic through a local proxy — no separate client is needed.
- **Modular plugins and botbases**: training, alchemy, trade, party, quest, skills, inventory, map,
  statistics, protection and more, discovered from `Data/Plugins` and `Data/Bots`.
- **Per-character configuration**: every character keeps its own profile, player configuration,
  auto-login data and log files.
- **Multi client**: run several characters side by side, each with its own isolated configuration.
- **Self contained distribution**: a single `TNBot.exe` extracts what it needs on first start.
- **Automatic updates**: the bot checks the release channel, asks for confirmation, downloads and
  applies the update without touching the configuration.

---

## Download

Get the latest release from the **Releases** page:

| File | Description |
|---|---|
| `TNBot-full.exe` | Single file, every feature |
| `TNBot-lite.exe` | Single file, without the Item Mall feature |
| `TNBot-full-app.zip` / `TNBot-lite-app.zip` | Folder distribution, used when antivirus blocks self extraction |

The self-contained builds include the .NET 8 runtime, so nothing has to be installed on the target
machine. The folder distribution also needs nothing extra when built self-contained.

The bot checks GitHub Releases after start-up (and from **Tools → Check for updates**), asks for
confirmation, downloads the package, verifies its SHA-256 and applies it without touching the
configuration. See [docs/UPDATER.md](docs/UPDATER.md).

---

## Quick start

1. Put `TNBot.exe` into a folder you can write to (for example `D:\TNBot\`).
2. Run it. The first start extracts the application into `App\<payload-id>\`.
3. Pick your Silkroad client directory (`sro_client.exe`) when the bot asks for it.
4. Configure the profile (account, server, character) and press **Start**.

### Several characters

```powershell
TNBot.exe --instance TN_Character_A
TNBot.exe --instance TN_Character_B
```

Every instance gets its own directory under `Instances\<name>\` (profile, player configuration,
`autologin.data`, logs). The application itself is shared, so an update is applied once for all
instances. See [docs/MULTI_INSTANCE.md](docs/MULTI_INSTANCE.md).

---

## Repository layout

| Path | Description |
|---|---|
| `Application/TNBot` | Main application (WinForms) |
| `Botbases/` | Training, alchemy, lure, trade |
| `Plugins/` | Chat, command center, general, inventory, items, log, map, party, protection, quest, server info, skills, statistics |
| `Library/TNBot.Core` | Core engine (network, packets, game objects, configuration) |
| `Library/TNBot.FileSystem`, `Library/TNBot.NavMeshApi` | Archive access and navigation |
| `Library/TNBot.Loader.Library` | Native x86 loader (C++, injected into the client) |
| `SDUI` | UI toolkit (vendored) |
| `Build/` | Build output; `Build/Data/Languages` and `Build/Data/Scripts/Towns` are tracked data |
| `docs/` | Build, deployment and feature documentation |
| `tools/` | Build, packaging and test scripts |

---

## Build

Requirements:

- Windows 10/11 (x64)
- Visual Studio 2022 or 2026 with the **Desktop development with C++** workload
- .NET 8 SDK (or newer SDK targeting `net8.0`)

```powershell
# Build the solution (C# + the native loader)
powershell -ExecutionPolicy Bypass -File build.ps1 -DoNotStart -Configuration Release

# Package the distributions (single file + folder)
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1
```

Detailed instructions, parameters and verification steps: [docs/BUILD.md](docs/BUILD.md).
Packaging and update behaviour: [docs/DEPLOY.md](docs/DEPLOY.md).

---

## Contributing

- `main` is protected: every change goes through a feature branch and a pull request.
- Branch names: `feat/<topic>`, `fix/<topic>`, `chore/<topic>`.
- Pull requests must keep both editions building and must not break the tests:

```powershell
powershell -ExecutionPolicy Bypass -File tools\phase6\Test-BuildOutput.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-Instances.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-UpdateFlow.ps1
powershell -ExecutionPolicy Bypass -File tools\phase7\Test-SourceEncoding.ps1
```

---

## License

TNBot is licensed under the **GNU Affero General Public License v3.0** — see [LICENSE](LICENSE).
It includes third-party components; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
