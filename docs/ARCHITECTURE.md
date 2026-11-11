# Architecture

This document describes how a running FunSRO Bot instance is put together and where a change
belongs. It is a map, not a tutorial; each section names the files worth reading first.

---

## 1. Process model

```
sro_client.exe  ──injected──▶  Client.Library.dll (x86, C++)
                                   │  proxies the game sockets
                                   ▼
FunSro.exe (WinForms, x86)  ──▶  FunSro.Core (net8.0-windows)
                                   ├── Data/Plugins/*.dll   (IPlugin)
                                   └── Data/Bots/*.dll      (IBotbase)
```

- **`Application/FunSro`** is the shell: main window, dialogs, menu, profile selection, update
  coordinator. It owns the UI thread and nothing else.
- **`Library/FunSro.Core`** is the engine: networking, packet handling, the game object model,
  configuration, logging and the fork-specific policies.
- **`Library/FunSro.Loader.Library`** is the native DLL injected into the client. It is what makes
  `Kernel.Proxy` able to see the client's traffic. It must stay **x86** and keep the name
  `Client.Library.dll` (the client manager looks for exactly that name).
- **`SDUI`** is the vendored UI toolkit; treat it as a third-party dependency.

The bot does not run its own game client. It launches the one the user selected, injects the
loader, and works with the traffic that the loader forwards through a loopback proxy.

---

## 2. Connection and packet flow

```
game client ──▶ Client socket ──▶ Proxy.HandleReceivedPacket
                                      │  direction: Client → Server
                                      ▼
                                 SecurityProtocol (Blowfish, 8-byte blocks)
                                      ▼
                                 PacketManager.CallHook  (IPacketHook may replace the packet)
                                      ▼
                                 PacketManager.CallHandler (IPacketHandler per opcode)
                                      ▼
                                 PacketManager.CallCallback (waiting AwaitCallback)
                                      ▼
                                 Server socket ──▶ game server
```

| File | Responsibility |
|---|---|
| `Library/FunSro.Core/Network/Socket/Proxy.cs` | Owns the client side and the gateway/agent connections; decides the destination of each packet |
| `Library/FunSro.Core/Network/Socket/Server.cs` | The upstream socket; `Send` is the only way to reach the game server |
| `Library/FunSro.Core/Network/Protocol/SecurityProtocol.cs` | Key exchange, Blowfish setup, framing |
| `Library/FunSro.Core/Network/PacketManager.cs` | Public façade: handlers, hooks, callbacks, admission API |
| `Library/FunSro.Core/Network/ActionAdmission.cs` | The single-action admission state and its evidence rules |
| `Library/FunSro.Core/Network/Handler/**` | One class per server opcode |
| `Library/FunSro.Core/Event/**` | Event bus used by plugins (`EventManager.FireEvent`) |

Two rules matter when touching this layer:

1. **`PacketManager._lock` is the transaction boundary.** Callback registration, action admission
   and sending all take it. Never send a packet outside it while holding admission state.
2. **Only a native server response releases an action.** `ActionAdmission` never expires a pending
   action on a timer; timers at most allow a *recovery* request.

### Action admission in one paragraph

Only one skill or basic attack may be outstanding per server connection. `TrySendSkillAction`
records the action (`ActionAdmission.TryRecord`) and sends it under the lock; `ObserveSkillAcceptance`,
`ObserveSkillProgress`, `ObserveSkillRejection`, `ObserveActionResponse` and `ObserveRecurringAction`
release or update it from the server's packets. `TryBeginTrainingActionRecovery` decides when a
stalled action may be retried, using an optional confirmed-approach sample
(`HasConfirmedApproach`) rather than a plain timeout.

---

## 3. Game state

`Library/FunSro.Core/Game.cs` is the live snapshot: `Player`, `SelectedEntity`, `Party`, the PK2
file systems, and `Ready`. Everything under `Objects/` is a typed view over that snapshot:

| Area | Examples |
|---|---|
| `Objects/Spawn` | `SpawnedPlayer`, `SpawnedMonster`, `SpawnedNpc`, `SpawnedCos`; `SpawnManager` tracks them by unique id |
| `Objects/Skill` | skill definitions and the cast manager |
| `Objects/Inventory` | items and equipment, by slot |
| `Objects/Party`, `Objects/Quests`, `Objects/Job`, `Objects/Exchange`, `Objects/Cos` | the corresponding subsystems |
| `Objects/Position.cs`, `Objects/Region.cs` | world coordinates; dungeon regions use a different mapping |

`Game.Ready` means the character is in the world and can act. Most send paths check it; do not
remove it as "redundant" — it is what prevents sending during a loading screen.

---

## 4. Bot loop

`Kernel.Bot` (`Library/FunSro.Core/Bot.cs`) owns one `IBotbase`, one `CancellationTokenSource` and
one background task. `Bot.Start()` refuses to run twice or while offline; `StopByUser` bumps a stop
revision so a stale UI click cannot restart a run the user already stopped.

A botbase (`Botbases/FunSro.Training`, `Alchemy`, `Lure`, `Trade`) implements `IBotbase.Tick()`,
which runs bundles in priority order. In `FunSro.Training`:

```
Tick()
 ├── TrainingTrialGuard.Check()      stop everything if a trial/limit is violated
 ├── Loop, Movement, Attack, Buff, … bundles
 └── bounded stop conditions
```

Fork-specific guards that a new bundle must respect:

| Type | Purpose |
|---|---|
| `BoundedTrainingPolicy` | Allowed monster, confirmed-kill counting, 45 s deadline, HP/MP floors, "first combat proven within 15 s" |
| `WaypointProgress` / `WaypointPositions` | Server-confirmed movement: arrival only from a fresh stop packet, never from the interpolated entity position |
| `ItemUseEvidence` | Correlates a potion/scroll request with the server's answer; blocks a second use while one is pending |
| `LoginRecoveryPolicy` | Login state machine with clamped timeouts, bounded retries and a manual-intervention terminal state |

`AttackBundle` cancels its own old action at most once when the target changes and stops training if
the cancellation is not confirmed. It never resubmits a skill whose outcome is unknown.

---

## 5. Extensions

`Library/FunSro.Core/Plugins/ExtensionManager.cs` scans `Data/Plugins` for `IPlugin` and
`Data/Bots` for `IBotbase`, instantiates every public non-abstract implementation, and registers any
`IPacketHandler` / `IPacketHook` it finds. Disabled plugins are recorded in the profile and are
instantiated but not enabled.

Consequences:

- Adding a plugin means adding a project that outputs into `Build/Data/Plugins`; no registration
  code is needed.
- A plugin is just a DLL loaded with `Assembly.LoadFrom` into the bot process. It has full rights;
  see the network section of [SECURITY.md](../SECURITY.md#network-behaviour).
- Events (`OnLoadPlugins`, `OnLoadBotbases`, `OnSetBotbase`, …) are fired by the manager, not by the
  application.

---

## 6. Configuration and instances

| Store | Type | Where |
|---|---|---|
| Global config | `FunSro.Key{Value}` text | `User/<profile>/<name>.rs` |
| Player config | key/value | `User/<profile>/Config/…` |
| Saved accounts | DPAPI-protected JSON | `User/<profile>/autologin.data` |
| Instance home | directory + locks | `Instances/<name>/`, `.instance.lock` |
| Update pointer | JSON | `active.json` next to the launcher |

- `Components/GlobalConfig.cs` and `PlayerConfig` are the accessors. `InstanceManager` resolves the
  home directory, seeds a new instance, and enforces the single-instance lock.
- `ProfileManager` switches profiles and migrates a legacy `User/` layout.
- `.rs` files are **plain text**. They are keys and values, not secrets; do not store a password in
  one.

---

## 7. Fork services in `FunSro.Core`

These exist only in this fork and are where most recent behaviour lives:

| File | Role |
|---|---|
| `Components/SecretProtector.cs` | DPAPI wrapper (`FSP1` payloads) used by the account store |
| `Components/LoginRecoveryPolicy.cs` | Login state machine |
| `Components/ItemUseEvidence.cs` | Item-use correlation |
| `Components/WaypointProgress.cs` | Server-confirmed movement and arrival |
| `Network/ActionAdmission.cs` | Action admission rules |
| `Update/FunSroUpdateStore.cs` | Signed, transactional local update apply |
| `Update/ProductReleaseVersion.cs` | SemVer ordering for the product version |
| `Log.cs` | One logger; `Log.Error(object)` for messages, `Log.Fatal(Exception)` for exceptions |

The first five are pure enough to unit test without a game client; see `tests/FunSro.Tests`.

---

## 8. Threading rules

| Context | May touch |
|---|---|
| UI thread | forms, `Game` reads, `PlayerConfig` reads |
| Bot task | bundles, `PacketManager` send paths, `Game` reads |
| Network threads (`Client`, `Server`) | `PacketManager.CallHandler/CallHook/CallCallback` under `_lock` |
| Maintenance process | `FunSroUpdateStore` only, and only while the bot and game are closed |

Anything that crosses a thread boundary and touches admission, callbacks or inventory state must go
through `PacketManager._lock` or an equivalent explicit gate. A `lock` in a bundle is almost always a
bug: it should be an engine method instead.

---

## 9. Where to add code

| Change | Location |
|---|---|
| New server opcode | `Library/FunSro.Core/Network/Handler/<area>/<Name>Response.cs` |
| New game object field | the matching `Objects/` type and the handler that reads it |
| New training decision | a bundle under `Botbases/FunSro.Training/Bundle/` guarded by an existing policy |
| New user-facing feature | a plugin under `Plugins/FunSro.<Name>` |
| New UI | `Application/FunSro/Views` (or `SDUI` for a reusable control) |
| New pure rule | a small class in `FunSro.Core/Components` plus a test in `tests/FunSro.Tests` |
| New build/verification step | `tools/<phase>/` and `.github/workflows/ci.yml` |

Do not edit `FunSro.sln`, `*.csproj`, `*.Designer.cs` or `*.resx` for a normal change; these files are
generated or define the shipping layout, and a change there needs its own review.
