# FunSRO Bot — TNBot adoption checkpoint — 2026-10-28

## Current outcome

Independent fork: `E:\SRO\ISRO_R_PROJECT\06_Tools\FunSRO_TNBot_Fork`.
Upstream: https://github.com/ncthi33/TNBot at `367c8ad687970636ee0ac91094876e1e33d70042`.
The supplied `E:\SRO\TNBot-main.zip` matches **1093/1093** upstream tracked files after CRLF/LF normalization.

**Actual login succeeded:** after the user supplied and authorized the ExpBase test account, the independent fork accepted secondary authentication, connected to Agent, selected ExpBase Lv.50, and logged `Game loaded!` at 09:00:05 local time. The UI showed **Ready**, ExpBase, HP5984/5984 (later5982/5984), MP1911/1911, Grassland map and pet. Skills UI showed the actually learned **Anti Devil Bow - Missile Lv.9**. This is live application/protocol evidence, not synthetic/OCR evidence.

Successful session: FunSRO PID8212; its own client PID25864. Auto Start Bot is OFF. No cast, attack, movement, loot or Auto Hunt was issued by the agent. Leave this successful session available to the user; do not automatically relog or start combat.

## Critical compatibility setting

The working reference is `E:\SRO\TNBot-full-2.11.0-app\TNBot.exe`, version2.11.0, PID22576/client13120. Its five whitelisted non-secret global settings proved **GameClientType.Rigid**, division0/gateway0, and the same `03_Client\SRO_Client.exe` path. No account store from that installation was opened or copied.

Our first profile was incorrectly configured as Global. That test reached Gateway but failed server-list parsing with EndOfStreamException before credential submission. Its own PIDs14312/11188 were cleaned. Correcting the profile to **Rigid**, without changing the decoder or connection algorithms, produced successful login and Ready. Do not misinterpret that older exception in the shared daily log as a Rigid-session failure. The successful configuration logged one account-login submission.

No UAC or elevation was needed for this actual launch. Codex was not elevated. The client files, production server and SQL were not modified. This uses TNBot's existing client-attached loader/proxy architecture, rather than the old WPF SendInput/OCR architecture.

## Build and functional preservation

- WinForms, .NET8 Windows, x86, Full edition. Visible product/title/About: **FunSRO Bot**; internal TNBot assembly names/namespaces/plugin IDs retained.
- Release MSBuild build PASS; initial full build had221 inherited warnings, final incremental build0 errors/0 warnings. The latter does not mean all inherited warnings were fixed.
- Output layout audit PASS; native C++ `Client.Library.dll` built as x86; **17 Plugins / 7 Botbases**.
- Real read-only PK2 data: version234, **14659 character / 21222 item / 32988 skill records**.
- Skill952: `SKILL_CH_BOW_CRITICAL_A_09`, Lv9, MP68, reuse4000ms.
- Skill1385: `SKILL_CH_FIRE_GIGONGTA_B_09`, Lv9, MP424, reuse9000ms.
- Metadata-only installed/built comparison: Training406/406 common method signatures/raw IL identical; FileSystem232/232, NavMeshApi611/611, Skills229/229, Protection174/174, Inventory157/157. App/Core/General differ after fork changes and metadata-token shifts. Full byte-for-byte source equivalence of the entire distribution is NOT established.
- Original targeting, attack, buff, protection, movement, loot and inventory engines remain in place; no rewritten combat engine.
- LICENSE (AGPL-3.0), original authorship and THIRD_PARTY_NOTICES retained. No push/public distribution.

## Fork changes

- Removed global taskkill commands from build.ps1; building never stops running TNBot/game processes.
- Required Microsoft.Component.MSBuild when selecting Visual Studio; latest products alone could select SSMS.
- Disabled upstream self-update so it cannot overwrite this fork.
- Added `--offline`: blocks Game/Bot/client/proxy startup, packet sends and background server-status monitor. Skips shared update housekeeping while offline.
- Added `--single-login`: at most one automated account-login reservation per process; automatic EnterGame must match the explicitly selected character. It is NOT a persistent cross-process attempt ledger.
- Isolated runtime profile at `Build\Instances\ExpBase`; distributable credential-free template at `profiles\ExpBase`.
- Account setup helper accepts explicitly supplied credentials through stdin, not CLI arguments. Uses inherited TNBot account format; this is obfuscation, not a secure vault. Runtime account stores and logs are ignored by Git and must not be distributed.
- `Start-FunSRO.ps1` defaults to Offline; `-Online` starts the configured ExpBase client. Separate Desktop shortcut: **FunSRO Bot - ExpBase**. Do not launch a duplicate while the current profile is locked.

## Tests and evidence

**33/33 Rigid Offline checks PASS**: real data, MP boundaries, cooldown/duplicate guard, town buff policy, typed living-monster/player/NPC/dead filtering, inventory accounting, engine contracts, Target refresh/stop, Attack with no target, offline startup/send guards, and single-login reservation.

**3/3 isolation checks PASS**: active profile lock, path traversal rejection, independent profile path. The negative test's exception expectation was corrected to InvalidOperationException; the existing validation needed no change.

Offline UI loaded data/engines successfully and was closed. The subsequent online application reloaded the isolated saved ExpBase profile and entered the game. No claim of live combat, loot, navigation, target death/switching or reconnect validation.

Reproducible entry point: `tools\funsro\Test-Offline.ps1`.
Local ignored output: `artifacts\engine-tests-rigid.log`, `layout-test.log`, `offline-acceptance.log`, `build-console.log`.
Reviewable evidence: `docs\funsro\provenance.json`, `binary-comparison.json`, `installed-safe-settings.json`, `build-manifest.json`, `isolation-tests.json`.

## Next step and preserved project

Prepare a bounded Training configuration and choose skills from the actual learned list, then authorize a controlled combat test before pressing START BOT. The credential messages authorized login; they were not treated as authorization to start unattended combat.

Arabic/English UI cleanup, icon changes and remaining Vietnamese strings are future work. Do not migrate frameworks before preserving runtime behavior.

The former `FunSRO_Bot` source and baseline b9c77a7 are retained. Its Clientless counters remain Gateway24/24, Agent14/14, Authentication46/46. Its World Completion remains **BLOCKED BY MISSING NATIVE EVIDENCE**. Successful TNBot client-attached entry does not prove the old independent Clientless algorithm.

A large cross-project documentation shell command was rejected with `blocked by policy`; it did not update the old checkpoint. Documentation here was written through a scoped file edit instead. Do not rerun the rejected cross-project command.
