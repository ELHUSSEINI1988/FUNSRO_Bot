# FunSRO Bot product baseline

**Installed package — r5-maintenance-37 — OBSTACLE, TARGET DEFERRAL & RELOG FIXES DEPLOYED 2026-11-16**

Fourth session (07:30–07:36) revealed three connected defects after maintenance-36:

### A. Movement requests never progress (NativeMoveBlocked)
- Player stationary at X:-8269, Y:-2442 (±0.4m) for 5+ min
- B021 Patrol accepted, B023 shows zero displacement
- `TryTrainingMove` gave up on `CanWalkDirectly=false` without obstacle recovery

### B. Repeated target deferral loop (B070 error 0x10)
- 35 `B070 REJECTED error=0x10` with `playerInAction=True`
- Targets 79972, 90140, 253511, 253467, 253448 repeatedly deferred (`NativeObstacleRejection`)
- Same targets later killed successfully — **not permanently unreachable**
- Deferral loop while player never moved

### C. LoginRecovery not performing real relog
- 5 `OnStuckActionRecoveryExhausted` → `Retrying` → `Ready` in 1 second
- Session/connection/actor IDs unchanged
- `Game.Ready=true` caused immediate `Retrying → Ready` reset, skipping client restart

**Fixes:**
- `MovementBundle.TryTrainingMove`: Patrol now attempts `ObstacleRecovery.TryWalk` on `CanWalkDirectly=false` before logging `NativeMoveBlocked`.
- `ActionSkillCastResponse`: Error 0x10 only fires `OnTrainingTargetRejected` when `playerInAction != true` (action conflict vs. pathfinding obstacle).
- `LoginRecoveryPolicy.CheckTimeout`: Does not auto-reset `Retrying → Ready` for `Failure == ClientCrash`.
- `LoginRecoveryPolicy.TryClaimRecovery` / `CanResetFailedClient`: Allow recovery/reset for `ClientCrash` even when `Game.Ready=true`.

**Verification (Offline):** All InstanceProbe tests pass (90+ checks). No regression in maintenance-33/34/35/36.

**Release integrity:**
- `CorrespondingSource.zip` SHA-256: `29F3A08C5B98B32EBDD4A01BEA87CCC4DAF0E5B5B9E2AE9404404EDCDC788CAB`
- `manifest.json`: 592 entries, all SHA-256 verified
- `release.json`: maintenanceRevision `r5-maintenance-37`, sourceArchiveSha256 matches
- Deployed: `dist/FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5` (Core, Training, General, FunSro.exe)

**Rollback:** `artifacts/r5-maintenance-36-selective-rollback` contains genuine maintenance-36 DLLs.

**Live status:** Fixes deployed; requires live session to verify Patrol obstacle recovery, error 0x10 handling, and real client restart on stuck action.

---

**Installed package — r5-maintenance-36 — SKILLNOPROGRESS RECOVERY VIA CHARACTER RELOG DEPLOYED 2026-11-16**

Third stop at 06:05:54 and 06:11:23 — native action recovery budget exhausted (3/3 attempts). After the last successful cast (`06:05:15 B070 ACCEPTED skill=8578 target=91112`), the server returned **neither acceptance nor rejection** for subsequent skills. On restart, `B070 REJECTED result=0x02 error=0x0C` ("same other skills are already running") confirmed a server-side action that never ended. The restart reused the same client process (PID 24332), so the stuck action persisted.

**Fix:**
- `Botbase.cs`: On recovery exhaustion, fire `OnStuckActionRecoveryExhausted` event instead of `StopRun()`.
- `Main.cs`: Subscribe to event, call `LoginRecovery.Fail(LoginFailure.ClientCrash)` → full character relog (client restart + relogin).
- `LoginRecovery.cs`: Made class and `Fail` method `public`.
- `FunSro.csproj`: Added `FunSro.General` reference.

**Verification (Offline):** All InstanceProbe tests pass (90+ checks). No regression in maintenance-33/34/35 fixes.

**Release integrity:**
- `CorrespondingSource.zip` SHA-256: `F1EB90B633A2687C2C72BFDF0F12C990E976AE7F8C0F726715EFA4274C701208`
- `manifest.json`: 595 entries, all SHA-256 verified (0 errors)
- `release.json`: maintenanceRevision `r5-maintenance-36`, sourceArchiveSha256 matches
- Deployed: `dist/FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5` (Core, Training, General, FunSro.exe updated)

**Rollback:** `artifacts/r5-maintenance-35-selective-rollback` contains genuine maintenance-35 DLLs.

**Live status:** Fix deployed; requires live session to verify relog triggers on SkillNoProgress exhaustion.

---

**Installed package — r5-maintenance-35 — FELLOW DOSE + PET REVIVAL LIFECYCLE FIX DEPLOYED 2026-11-16**

Two separate `[Training.ItemPending]` stops came from consumable requests that this server applies without a B04C, so they never left `Unknown` and fenced Training:

1. A targeted Fellow Cure (`slot=84; item=9227; code=ITEM_COS_P_CURE_ALL_02; target=241317; requestTick=199282875`) fenced at 23:12:54 and 04:47:59; the old gate compared the rebuilt `Game.Player` by reference and never recognised its own character. The pet had died at 23:12:41 (`3040` Summoned → Dead, slot 71 / item 41181).
2. An automatic pet revival (`request=704C; sourceSlot=19; petSlot=71; requestTick=221804125`) stayed `Unknown` at 05:28:06 with no B04C and no `3040`, and the watchdog stopped Training at 05:28:16 (`slot=19; item=41202; code=ITEM_PET2_GOODS_REVIVAL_EXP0_07; ageMs=15421; timedOut=True`). The same potion revived the pet at 06:03:52 (`outcome=Acknowledged`, `3040 Dead→Active`), so the 05:28 request remains `Unknown`, not a proven failure.

The published maintenance-34 fix was also ineffective at runtime: root `FunSro.Core.dll` contained `LocalValidationFailed`, but `Data/Plugins/FunSro.Core.dll` — the path the loader uses — did not. Maintenance-35 replaces both.

- Character identity is the stable `UniqueId` (reference equality kept as fallback) in the combat gate, self-cure, pet recovery and Fellow observation.
- A 6-byte `slot + Tid + pet slot` revival whose destination resolves to an inventory pet is recorded as `IsPetRecovery` with `PetSlot` and `PotionPlayer`; it is not a targeted Fellow dose and no new send path was added.
- Combat, movement and the item gate are released only when **every** pending request is a timed-out, correlatable Fellow dose or pet revival for the same character. Ambiguous, slotless, fresh, non-Fellow or multiple unrelated requests still fence.
- `BlocksPetRecovery` stays strict: any known non-expired request or colliding source slot still blocks another revival, and a revival is never retried automatically. Nothing is cleared; the original request, its source slot, tick and `Unknown` outcome stay recorded. No duplicate Cure or Revive Stone.
- Focused probes pass: `training-item-stall` (rebuilt identity, multiple stale doses, stale-revival isolation, strict recovery fence, fresh fencing, Return expiry, late/duplicate ACK, ghost slot), `training-single-button-fellow`, `pet-revival-pending` 3/3, `player-cure-pending` 9/9, `movement-compatibility` 24/24, `buff-wire`. Release x86 builds with 0 errors.
- Published files: Core `F9DFAE15…` (700,416), Training `DC907240…` (274,944), FunSro.dll `2E41600E…`. Both `FunSro.Core.dll` copies are the same build. The archive, release and manifest hashes are recorded in the installed `release.json` and `manifest.json` (authoritative; not repeated here because this baseline travels inside the archive). Rollback to the actual maintenance-34 is `artifacts/r5-maintenance-35-20261116-051826-staging/rollback-maintenance-34` (12 files, `rollback.sha256.json`, 12/12 verified); a pre-change backup is `artifacts/r5-maintenance-35-pre-pet-recovery-rollback-20261116-055604`.
- Live (log only, no GUI): 06:03:51–06:05:54 revived the pet in about 1 s (`3040 Dead→Active`, then `Active→Summoned`) and produced 24 credited `DAMAGE`, 30/30 `B070 ACCEPTED playerIsExecutor=True`, 20 `TargetSwitch`, 6 Patrol and 0 `Training.ItemPending`. At 06:05:54 Training stopped for a separate reason: three `No native progress after the skill window` (`8788/90140`, `8698/253403`, `8578/253369`) ending in `Native action recovery budget exhausted; stopping without resubmission`; the last carried `kind=Patrol; request=7021; matchedB021=False`. A restart at 06:10:48 repeated the same stop at 06:11:23 with `B070 REJECTED result=0x02 error=0x0C` ("same other skills are already running") and still 0 `Training.ItemPending`. Full Live PASS is not declared.
- TheOnly profile, region 20316 / radius 100 and the desktop shortcut are preserved. See the [checkpoint](../DEVELOPMENT_CHECKPOINT.md).

---

**Installed package — r5-maintenance-24 — LIVE COMBAT VALIDATED 2026-11-14**

Full town cycle (Alexandria → Baghdad → Kirk) and sustained combat at Kirk (Region 22358, 100 m radius) verified live with TheOnly (lv.130 Chinese wizard). Combat session 20:20:49–20:23:45 (3+ minutes, zero client crashes):

- B070 attack acceptance: every skill → `B070 ACCEPTED playerIsExecutor=True`
- Damage/kills: `DAMAGE fatal=True defeated=True credited=True` + `DEATH`
- Target switching: continuous `TargetSwitch` with native cancellation
- Buff/attack coexistence: player HP stable, buffs active
- Patrol movement: `PatrolSourceRebased` generations 1–16, `MovementSuperseded` between combats
- Movement fix safety: `CanReleaseInterruptedPatrol` engine-based confirmation working
- Release integrity: source SHA-256 `9EA979355F42C76A0BB18F9450F474C08BCB7277814DBF5BBB0C978A444BBC1C`, all key file hashes match manifest (559/559)

Selective combat logging via `FunSro.Training.checkBoxDetailedCombatLog` (default false). Rollback to maintenance-23 available at `artifacts/r5-maintenance-23-selective-rollback`. No TheOnly profile/Training changes. No maintenance-25 published.

See [checkpoint](../DEVELOPMENT_CHECKPOINT.md).

---

The latest deployment preflight verified maintenance-3 at 231/231 and confirmed that TheOnly was actively training on that package. The bounded Start fix remains built and tested in source pending an idle cutover. No full live town cycle was observed. See the [checkpoint](../DEVELOPMENT_CHECKPOINT.md).

The bounded manual Start settlement change is source-only. Both focused Offline paths reached an accepted attack, with either a late authoritative stop on the same connection or an eligible owned recovery after the independent observation deadline. Maintenance-3 remains installed due to active TheOnly operation. See the latest [checkpoint](../DEVELOPMENT_CHECKPOINT.md).

The installed maintenance-3 package verified 231/231 on November 14. Live logs attributed the 05:59 manual Start disconnect to local recovery of an accepted Patrol inherited from the previous run. The source fix preserves the connection while keeping movement fenced and passed a focused before/after test. Deployment is held while TheOnly is actively training. See the [checkpoint](../DEVELOPMENT_CHECKPOINT.md).

## Previous package — r5-maintenance-34 — superseded 2026-11-16 (fix not effective at runtime)

**Historical state:** FunSRO Bot ran from `dist/FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5` with maintenance-34. TheOnly (lv.130 Chinese wizard) had completed a full town cycle (Alexandria → Baghdad → Kirk) at 18:44:03 and sustained combat at Kirk (Region 22358, 100 m radius) for 3+ minutes (20:20:49–20:23:45) with zero client crashes. Its `Data/Plugins/FunSro.Core.dll` was `30AEF1A962886F52E3F12A543C4A02658E70B8D0BE73EA8C0167DE30F4270611` and lacked the `LocalValidationFailed` validation that the root copy `78E94A68CB2811754D58624AB60CA6827D5FE2FD1BA1DEA8D67DB7CDC2788862` contained, so the fix never loaded.

The package contains 559 verified production files as recorded then (the installed map manifest actually held 593 entries). Source archive SHA-256: `1CED86A0E17F2A45CCB5ADB445D7ECA9AE97F7F5640261CC216F13E9E5A60ED5` (matches release.json). Key file hashes:
- FunSro.Core.dll (root): `78E94A68CB2811754D58624AB60CA6827D5FE2FD1BA1DEA8D67DB7CDC2788862`
- FunSro.Training.dll: (hash in manifest)
- FunSro.exe: `cf2c461bfa19f990b46f1a5cf08eaeaad822725d98ddf82d4861947201a357d0`

All match manifest. Clean packaged source commit `8301d4b` (1,339 source archive entries matched Git after line-ending normalization). r4 and r3 remain verified previous packages.

Rollback to maintenance-33: `artifacts/r5-maintenance-33-selective-rollback` contains CorrespondingSource.zip, FunSro.Core.dll, FunSro.Training.dll, manifest.json, release.json.

Selective combat logging via `FunSro.Training.checkBoxDetailedCombatLog` (default false). No TheOnly profile or Training settings changed.

The FunSRO desktop shortcut launches `dist/FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5/FunSRO Bot.exe` and selects the saved TheOnly profile from that installation's populated `User` directory. The TNBot shortcut points to the separate reference installation.

The in-place maintenance revision is recorded in the installed r5 release.json with its source archive hash. The rollback instructions are in the checkpoint.

## Previous Daily RC — ContinuousTrainingRecovery — 2026-11-11

The exact release package ran live with a byte-matched isolated TheOnly profile. The previous owned session and the test session were closed normally. Auto Hide read True and hid Silkroad PID 10108, HWND 0x1D0CEE. Turning it off in the isolated profile restored the actual window, and turning it back on hid the same window. Training and the same connection continued during both changes.

TheOnly logged in and Auto Start ran at 11:40:04 Kuwait. Patrol 1 matched B021 and received B023; PatrolStopObservedLate retired it. A second Patrol was accepted, followed by combat target changes. No automatic Stop or resynchronization was observed in the 34-second Training window. Manual Stop succeeded at 11:40:38. A natural owned reconnect and live HWND recreation did not occur, so automatic recovery and reapplication to a recreated window remain Offline validated. The saved AutoReconnect, RestartOwnedClient, automated login and Auto Start are enabled, and login Return Scroll is disabled. The configured KeepReconnecting remains subject to the bounded Patrol recovery policy.

Configured automation applied Hit Scroll and Dodging Scroll and issued an Energy of life 4th degree request. No Revival Stone, Reverse or Clock use was logged; inventory counts were not audited. No original settings were edited. Both packages verified 229/229 and the seven protected settings matched. Both shortcuts now use this package and the original TheOnly profile and User directory. No session was launched again after the test.

Rollback: artifacts/ObservedBacktrack20261111/ContinuousTrainingRecoveryRollback. Evidence: artifacts/ObservedBacktrack20261111/continuous-cutover-live-evidence.log.

## Previous Daily RC — PatrolStopEvidence — 2026-11-11

Live acceptance used the already running isolated TheOnly session (bot PID 16152, owned client PID 2356). Training was resumed at 09:04:02 Kuwait. The natural qualifying case occurred at 09:08:11, about four minutes later, with no induced obstacle or restart. Patrol generation 19 wrote one 15/15-byte request to (-8400.3, -2548.2), Region 20059, and matched B021. The latest server sample remained the departure B021Source #725. At 09:08:23 PatrolStopEvidenceTimeout stopped Training automatically. No further Patrol write followed. A later Start at 10:14:19 kept generation 19 fenced and stopped again at 10:14:24 without a movement write. That later Start was observed in the existing log, not initiated for this acceptance step. No server-arrival claim.

The approved package uses the exact tested Core and Training binaries. Release audit and 229/229 hashes passed. The previous Daily package remains at its original path, with a saved pointer and shortcuts for rollback. The current test session was left Connected–Ready. Future launches through both desktop shortcuts use the new Daily with the original external User directory and TheOnly profile. Seven protected settings matched their saved hashes.

Rollback: artifacts/ObservedBacktrack20261111/PatrolStopEvidenceRollback. Live evidence: artifacts/ObservedBacktrack20261111/missing-stop-live-acceptance.log.

## Previous Daily RC — BacktrackingRecovery — 2026-11-11

**FunSRO Bot v0.1.0-beta.3 — BacktrackingRecovery Daily RC** uses the independent dist/FunSRO-Bot-v0.1.0-beta.3-BacktrackingRecovery-20261111 folder. Both desktop shortcuts retain Profile TheOnly and the original external User directory.

Both final Offline acceptance cases passed on Arabia Coast with the production movement executor and a loopback-only fixture. After successful recovery, the next production Training tick retained a reachable target and admitted a new basic attack with no pre-existing action or item pending. In the failure case, two rear legs were confirmed, the first side stopped off goal, the opposite side was dispatched once, and its settled miss deferred the blocked optional target. The production selector found a reachable replacement without stopping Training. No live collision, backtracking, or attack after a detour was exercised during this release.

The alternate-side fix uses the latest confirmed stop after the verified rear steps, keeps the side orientation anchored to the original blockage, and excludes the failed endpoint from the new corridor. It does not retry an unresolved leg. Release x86, package dependency and source audit, and 229/229 package SHA-256 checks passed. The existing PatrolCorrection release remains available for rollback with its prior pointer and shortcuts saved.

Rollback: close the bot and client, then restore the saved desktop shortcuts, pointer and documents from artifacts/ObservedBacktrack20261111/DailyRollback. The previous Daily binaries are still at their original path.

## Previous Daily RC — PatrolCorrection — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — PatrolCorrection Daily RC** uses the canonical `dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ReturnCorrection-20261110` path. The shortcuts load Profile TheOnly and the original external User directory. See the [Daily pointer](CURRENT_DAILY_RC.json).

- A matching B021 can provide a new start for the already accepted Patrol segment after native clearance. The existing isolated live session logged eight rebases. Restart still requires a fresh stopped server position before retiring the interrupted Patrol. Its evidence remains Offline within the 13/13 focused checks.
- Both packages verified 229/229 files. The seven settings and both shortcuts matched their saved hashes. For rollback, close the bot and client, move the current Daily aside and restore `artifacts/PatrolCorrection20261110/DailyRollback/PreviousDaily` to the canonical path. Restore the saved pointer and docs from that rollback directory.

## Previous Daily RC — ObstacleRecovery B021 — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — ObstacleRecovery B021 Daily RC** uses `dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ReturnCorrection-20261110` with Profile TheOnly and the original external User directory. The [Daily pointer](CURRENT_DAILY_RC.json) identifies the installed build and rollback.

- The destination ledger records the B021 receipt origin. The Training movement callback and ledger require matching destination and session evidence. The previous isolated run confirmed first Patrol acceptance and continued Training through seven target changes. Offline verification covered 9 receipt checks and 4 integration guards. Physical obstacle bypass and confirmed arrival remain outside the live evidence.
- The deployed DLLs match the live-tested binaries. Both packages passed 229/229 manifest checks and all seven settings and both shortcuts matched their saved hashes at cutover. To roll back, close the bot and client, move the current installation aside, and restore `artifacts/PatrolReceipt20261110/DailyRollback/PreviousDaily` to the canonical path. Restore the saved pointer and docs from that same rollback directory. The shortcuts already target the canonical path.

## Previous Daily RC — ObstacleRecovery — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — ObstacleRecovery Daily RC** uses `dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ReturnCorrection-20261110`. The [Daily pointer](CURRENT_DAILY_RC.json) records the active build and rollback. Use the adopted package's `CorrespondingSource.zip` as its source baseline.

- Settled optional obstacle failures can defer a target, patrol point or centre walk so Training can continue. Recovery uses the existing NavMesh, native clearance and server position evidence. B021 is acceptance only. Mandatory Return, unresolved motion and manual Stop retain their safeguards. TheOnly keeps the saved 100 m radius.
- The integrated package passed 4/4 focused Offline checks and release audit. Prior 14/14 obstacle results remain applicable within their original scope. Physical obstacle bypass and Training resumption on this build are not yet Live Confirmed. No new session was started.
- Both packages passed 229/229 SHA-256 checks. Seven protected settings and both shortcuts were unchanged. For rollback, close the bot and client, move the current installation aside and restore `artifacts/ContinuousObstacleRecovery/DailyRollback/PreviousDaily` at the canonical path. Restore the saved pointer and docs from the same rollback folder. The shortcuts already target the canonical path with Profile TheOnly.

## Previous Daily RC — ReturnCorrection PatrolGuard — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — ReturnCorrection PatrolGuard Daily RC** uses the original ReturnCorrection installation path. The [Daily pointer](CURRENT_DAILY_RC.json) records the active build and rollback.

- Patrol and ordinary centre walks check native movement collision. The final blocked patrol candidate cannot be sent after the bounded search. Normal Training admission, the 100 m profile radius, and strict correction and obstacle recovery remain as documented below.
- The exact package passed 3/3 focused Offline checks and 229/229 hashes. The earlier natural Training window on the ReturnCorrection Daily showed Auto Start and target changes without logged Return. No fresh live movement or collision recovery was exercised for PatrolGuard.
- The two shortcuts and external settings were preserved. To roll back, close the bot and its client, move the current installation aside, restore the saved `PreviousDaily` folder from `artifacts/NormalMovementValidation/DailyRollback` at the original installation path, and restore the saved Daily pointer and baseline. The shortcuts already target that path.

## Previous Daily RC — ReturnCorrection integration — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — ProductionReliability ReturnCorrection Daily RC** is installed at `dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ReturnCorrection-20261110`. The [Daily pointer](CURRENT_DAILY_RC.json) records the executable directory, TheOnly profile and original external User directory.

- Outdoor Return uses the saved Training Radius. An already queued distance-only Return can clear when a fresh stopped server position is inside that radius and the route has no independent obligation. Town, death, resource protection and outstanding native operations retain their existing guards.
- A position correction requires a newer same-session stopped position within a five-second wait before local replanning. Local obstacle recovery uses the existing native clearance and progress checks. A combat target with no safe route can be deferred when no recovery move was attempted.
- Release audit, 229/229 hashes and 8/8 targeted integration checks passed. Correction and obstacle evidence remains Offline. No movement or Training restart was triggered at cutover, so there is no new live bypass or resumption evidence. ProductionReliability's prior live evidence is retained with its original scope below.
- Both shortcuts were switched after the owned processes closed, preserving arguments and Profile TheOnly. Seven protected settings and the previous Daily package matched. With both processes closed, restore the saved desktop shortcuts and `CURRENT_DAILY_RC.json` from `artifacts/ReturnCorrection/DailyRollback` to return to ProductionReliability. The prior documentation is included in the snapshot.

## Previous Daily RC — ProductionReliability — 2026-11-10

**FunSRO Bot v0.1.0-beta.3 — ProductionReliability Daily RC** is installed at `dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ProductionReliability-RC-20261110`. See the [Daily pointer](CURRENT_DAILY_RC.json) and use the package's CorrespondingSource.zip for subsequent development. Build 2.11.1.2, engine 2.11.1, Core API 2.11 and configuration schema 1.

- Release audit passed. The new and previous Daily each matched all 229 manifest entries. The new executable matches the live-tested SHA-256. Packaged regression evidence is 23/23 Training/Fellow/Stop and 14/14 pet pickup.
- Both desktop shortcuts were retargeted after both owned processes closed, with the original external User path and explicit `--profile TheOnly --character TheOnly` arguments. All seven protected settings matched their saved hashes. Auto Start, Pickup and Reverse preferences were preserved.
- The previous UnifiedRecovery PickupReceipt Daily remains installed. With the bot and owned client closed, restore the two saved desktop shortcuts and `CURRENT_DAILY_RC.json` from `artifacts/UnifiedDailyRecovery/ProductionReliability/DailyRollback` to roll back. That directory also retains the previous baseline and checkpoint.

| Capability | Acceptance evidence |
| --- | --- |
| Gold Pickup by Pet | Live on the adopted bits. Ten different ground UIDs were sent and eight gold credits named Gold Pig. The gold receipt omits ground UID. |
| Pickup Timeout Duplicate Guard | Two natural timeouts without resubmission during the live window. Different UIDs proceeded. Recreated spawn case Offline. Live rejection and reordered receipts not observed. |
| Pet Inventory Item Pickup | Offline receipt coverage. No pet-bag item credited during this live window. |
| Fellow HP potion | Six accepted live on the same dosing implementation. Matching native result and fresh HP required. Local 5/15 s floors are conservative, with no verified server ready-at field. Unknown, late response, reject and protected transport covered Offline. |
| Training, Watchdog and Stop | Training advanced after a pickup timeout and Stop returned to Ready on the adopted bits. The existing idle pet timer remains independent of Training. Watchdog recovery, Return recovery and the Stop race retain their Offline evidence. |

The final pickup window used an isolated profile, no fabricated drops and no additional revival stone, Clock or Reverse. Three configured Rarity=0 training consumables were accepted because the separate training-item list remained enabled in the test copy. The previous run's one revival stone is recorded separately. See the [checkpoint](../DEVELOPMENT_CHECKPOINT.md) for the event and inventory evidence.

## Previous Daily RC — 2026-11-09

**FunSRO Bot v0.1.0-beta.3 — UnifiedRecovery PickupReceipt Daily RC** uses the tested package at dist/FunSRO-Bot-v0.1.0-beta.3-Daily-UnifiedRecovery-PickupReceipt-Candidate-20261109. The existing directory name is retained. The [Daily pointer](CURRENT_DAILY_RC.json) records the active installation. Use the package's CorrespondingSource.zip for subsequent development. Build 2.11.1.2, engine 2.11.1, Core API 2.11 and configuration schema 1. The acceptance scope below applies to this Daily RC.

- The new Daily and previous CollectionTrainingRecovery Daily each matched all 229 manifest lengths and SHA-256 hashes before activation. New Core SHA-256 is C69D89744D1E098986F2DFE62C082ED432E2C93E83854C1DDB9C3420DC6638ED. New Training DLL SHA-256 is 144E33985C5A28C971C69DCD0CAEE0377B049DF3D84A853BECCA83BE609661DD.
- Both desktop shortcuts target the approved executable, working directory and icon. They preserve the original external User path and launch-client argument and explicitly pass --profile TheOnly --character TheOnly. All seven original settings files matched the saved hashes. Auto Start remains enabled for the approved TheOnly profile, and Pickup and Reverse settings retain their saved values.
- The previous Daily remains at dist/FunSRO-Bot-v0.1.0-beta.3-Daily-CollectionTrainingRecovery-RC-20261109. To roll back with both processes closed, restore the two original desktop shortcuts and CURRENT_DAILY_RC.json from artifacts/UnifiedDailyRecovery/DailyRollback. That folder also retains the previous PRODUCT_BASELINE.md. The older AttackTargetRace rollback is still available through the previous Daily's saved pointer.

## Daily operation and acceptance

| Capability | Evidence |
| --- | --- |
| Gold Pickup by Pet | Live Confirmed with Don't Pick Up While Training enabled in isolated TheOnly. The bot sent 23 distinct ground IDs and the server returned 22 gold receipts naming pet UID 114204. |
| Pet Inventory Item Pickup | Not Yet Live Confirmed. No attributed SP_PICK_ITEM_COS bag update or slot/stack delta was observed. The packaged Offline receipt tests distinguish bag items, gold, character pickup and unrelated actors. |
| Pickup Timeout Duplicate Guard | Offline Validated + Bounded Live Observation. One ground ID timed out and was not sent again within the recorded window. |
| Training and Stop | Live Confirmed for ordinary combat. The server accepted 13 attacks and the isolated session returned to Ready on Stop. |
| Return Recovery | Offline Validated. Corrected route recovery requires fresh same-session stopped position evidence and bounded preflight. MoveNotAcknowledged does not permit a blind retry. |
| Combat Stall Recovery | Offline Validated. Target rejection handling and bounded native cancellation remain in place. The watchdog keeps unresolved actions fenced and Stop revokes recovery auto-resume. No natural live stall recovery is claimed. |

Prior Daily evidence remains available for Gold Pig auto-summon, automated login and [owned-client recovery](OWNED_CLIENT_DISCONNECT_RECOVERY_20261030.md). The new Daily retains the route policy and the saved character settings. See the [checkpoint](../DEVELOPMENT_CHECKPOINT.md) for live and Offline evidence locations.

Future repairs remain updates to the same product. Keep corresponding source, configuration isolation and rollback. Assign version changes under the existing update policy when an update is ready.

Fresh user data uses LocalAppData/FunSRO Bot. Existing explicit/legacy/portable layouts unchanged. No automatic move. Local updates copy an explicit stopped flat user-data root to private backup and migration snapshot, activate app/data pointer atomically, keep originals and previous pointer. Unknown schemas rejected; no destructive downgrade. Private snapshots may contain credentials: keep private, never ship in package/logs. No data values logged.

Start-FunSRO-Update.ps1 modes status/apply/rollback/launch-offline invoke the existing product maintenance host before UI/login initialization. Ordinary integrity only; no forced shutdown, elevation or in-use overwrite. Apply parameters: Store, TrustedKey, Channel, Manifest, Signature, Package, UserData, CurrentVersion. Independently provision public trust key; detached RSA-PSS/SHA256 signature verifies exact JSON, file/package hashes, dependencies, product/channel/schema and newer SemVer. No default key/feed invented. Bootstrap ZIP is not a signed auto-update. Online updater disabled.

Persist signature/manifest with each transaction. Status/launch-offline revalidate every installed file and signed metadata before starting selected app with matching --user-dir and --offline. User chooses online separately. Rollback uses previous matching app/config snapshot; failures before commit keep prior active version. Atomic pointer replacement is recoverable, not absolute power-loss durability. Never use full app directory as source data. Store outside source; session leases reject live maintenance. Future schemas require tested migration.

Offline tests use ephemeral fixture keys and synthetic settings, not production authority. Publisher signing/key provisioning remain external. No service/network update is deployed. See UPDATE_ARCHITECTURE.md for prior primitives; this baseline adds explicit host/launch validation and SemVer support.

### 2026-11-14 safe cutover status — maintenance-24 LIVE COMBAT VALIDATED

Maintenance-24 installed and verified 559/559. Full town cycle (Alexandria → Baghdad → Kirk) completed at 18:44:03. Sustained combat at Kirk (Region 22358, 100 m radius) validated 20:20:49–20:23:45 (3+ minutes, zero client crashes):

- B070 attack acceptance: every skill → `B070 ACCEPTED playerIsExecutor=True`
- Damage/kills: `DAMAGE fatal=True defeated=True credited=True` + `DEATH`
- Target switching: continuous `TargetSwitch` with native cancellation
- Buff/attack coexistence: player HP stable, buffs active
- Patrol movement: `PatrolSourceRebased` generations 1–16, `MovementSuperseded` between combats
- Movement fix safety: `CanReleaseInterruptedPatrol` engine-based confirmation working
- Release integrity: source SHA-256 `9EA979355F42C76A0BB18F9450F474C08BCB7277814DBF5BBB0C978A444BBC1C`, all key file hashes match manifest

Selective combat logging via `FunSro.Training.checkBoxDetailedCombatLog` (default false). Rollback to maintenance-23 available at `artifacts/r5-maintenance-23-selective-rollback`. No TheOnly profile/Training changes. No maintenance-25 published.

The complete town cycle and Return arrival are now observed live. Combat acceptance fully validated. Client stability improved (3+ min vs previous ~1 min crash).

### 2026-11-14 maintenance-4

Start Disconnect maintenance shipped in the existing r5 install. Package hashes match 231/231. Live login, Auto Start and normal Stop/Start continued through target changes and Patrol evidence without losing the Agent connection. The inherited unresolved Patrol case remains offline validated. The session ended the field test connected with Training stopped.

Repair/Storage confirmation is a separate source-only change with focused offline coverage. The complete live Return cycle remains blocked on transaction validation and positive identification of a permitted ordinary Return action. No town arrival, mandatory service sequence or post-town combat is credited.

### 2026-11-14 maintenance-5

The installed r5 now includes connection-scoped Repair and Storage receipt checks and matching pet transfer state checks. Package verified 231/231 and selective rollback to maintenance-4 verified 5/5. Offline service checks passed 21 assertions. The new revision ran on TheOnly and resumed Training after two natural unresolved Patrol recoveries. The live run ended at manual Stop in Kirk. The complete city cycle remains blocked because the live inventory exposed only Instant and Reverse scrolls, while the native Return selector also admits Instant variants. No controlled Return or city service was executed.

### 2026-11-14 maintenance-6

The existing r5 now admits only ordinary Return Scroll RefID 61 on the shared Return path and reports item success only for a matched receipt on the active connection. Focused Offline checks passed 16 assertions and package hashes match 231/231. Rollback to maintenance-5 verifies 5/5. The installed bot was opened through the current shortcut. The live city cycle remains blocked at Return initiation because the last verified inventory contains only Instant and Reverse variants and no permitted field alternative is established. Native tile checks identified four blocked script segments. A fifth failed native raycast, with local routing still unresolved after the prior bounded search.

### 2026-11-14 Kirk to Baghdad

Native offline planning verified a Kirk approach to the west gate 251 and a reference transition to Baghdad gate 249 with zero fee. A walk-only plan failed at the final connector. Live gate availability and strict outbound traversal remain unverified. Two local town-script detours passed geometry, while whole-script validation uncovered later blockers. No town cycle or new release was recorded. Maintenance-6 remains installed.

### 2026-11-14 maintenance-7 handoff verification

Installed maintenance-7 verified 231/231 and started from the existing shortcut. The rollback set reconstructs 228/231 maintenance-6 entries. Three previous plugin binaries are missing. Installed manual movement safety probe passed 14 scenarios and 63 assertions. Live Agent Ready placed TheOnly in Alexandria 23088. Its first town-script move had no matching B021, so the script halted without retry and services did not start. Baghdad travel, gates and the complete training loop remain unverified. See the checkpoint for the precise first movement and test coverage.

### 2026-11-14 Alexandria first-move diagnosis

Maintenance-7 remains installed, 231/231. A seven-file selective baseline passed a full simulated manifest reconstruction. Exact maintenance-6 rollback remains unavailable. The original Alexandria move passed admission but timed out waiting for matched B021. Socket write and raw receipt were not captured in the original run. Source-only per-frame diagnostics and a focused 4/4 loopback check distinguish TCP submission from matched acknowledgment. No new movement was issued on the unresolved live session. Town services and return to Kirk remain blocked.

### 2026-11-14 maintenance-8 diagnostics

Maintenance-8 verified 231/231 with a selective rollback to maintenance-7. The first two Alexandria moves each wrote 15/15 local bytes and matched B021, but script progression used estimated positions. Step 4 wrote 15/15 local bytes and timed out without a decoded correlated acknowledgment or position packet. The run halted without replay. The original first-move failure did not reproduce; server-side receipt and the later missing acknowledgment remain unresolved. The city cycle and return combat remain unverified.

### 2026-11-14 maintenance-9

Town bodies now require real position evidence before advancing. Focused fixture passed 32 assertions. The current package and simulated maintenance-8 rollback verified 231/231. During one live Alexandria attempt, first move wrote all 15 bytes locally and TCP traffic was received before decode, without a matching decoded B021 or valid stop. The script halted before services. The cause of the missing movement acknowledgment remains unresolved.

### 2026-11-14 maintenance-10 comparison

Installed diagnostics and rollback to maintenance-9 both verified 231/231. Native foot 7021 wrote 15/15 bytes and yielded a decoded actor B021 after 93 ms. No authoritative stop was captured. The town runner released the vehicle but halted before script movement submission. Same-state movement comparison, missing-ACK cause, city services and return to Kirk remain unverified.

### 2026-11-14 clean-connection movement test

Maintenance-10 verified 231/231. On a replacement Agent connection, the real first Alexandria script move wrote its full frame and matched B021 in 62 ms, then halted at PositionEvidenceUnavailable without reissue. No authoritative arrival, NPC service or return to Kirk was observed. Added source-only diagnostics for the strict position-source guard.

### 2026-11-14 maintenance-12

Installed maintenance-12 verifies 231/231, with verified maintenance-11 rollback. The strict path accepts independently received near-goal 3028 after matching acceptance, and skips an already-confirmed waypoint with no move. Focused town fixture 33 checks passed. The live Alexandria script cleared the first waypoint on trusted Spawn, matched B021 for step 2, then halted without replay for missing authoritative arrival evidence. No NPC services or return to Kirk occurred.

### 2026-11-14 maintenance-13

Trusted Spawn can now resume a later leading town waypoint without backtracking or skipping services. Release x86 and 7 focused entry checks passed. Package and rollback verify 231/231. The Alexandria live test confirmed the old step 2 via Spawn and reached the potion NPC with configured sale events. The next move matched B021 but halted without trusted arrival. Town completion, Kirk arrival and resumed combat remain unverified.

### r5-maintenance-15 — Alexandria and warehouse checkpoint

The current in-place r5 package is 0.1.0-beta.3 build 2.11.1.2, revision r5-maintenance-15. The installed manifest and reconstructed selective rollback to maintenance-14 each verified 231/231. The branded launcher and existing shortcut are restored. Kilo's estimated city progress remains available on ordinary moves with matched B021 and native progression; such steps remain labelled EstimatedPosition. Validated walking retains NavMesh preflight and qualifying off-corridor stops halt advancement. Personal warehouse dialogue uses the one-byte Storage option and matching B046. Storage receipt fixture 22/22 and manual movement fixture 63/63 passed. Live Ready and presence beside the warehouse were observed; full town-to-Kirk and combat acceptance remain open pending a safe and reconciled transaction checkpoint.

### r5-maintenance-24 — corrected release materials

The existing installed revision is maintenance-24. Core and Training portable PDBs link the corresponding archive to 408/408 checked project-source documents. The source archive SHA-256 is C76266E260E513AE583C06AB2943FF9C6BA94F1D1FB2936999163856B557E93E and the installed manifest verifies 559/559. No executable, settings or gameplay changes. The folder named maintenance-23 selective rollback does not establish rollback to that revision. See the development checkpoint for the discrepancy.

### 2026-11-14 — Rollback availability

| Revision | Rollback status |
| --- | --- |
| r5-maintenance-22 | Partial evidence only. The legacy folder labelled maintenance-23 contains maintenance-22 metadata, with 223/231 files matching when overlaid on the current package and the matching Training DLL/PDB absent. |
| r5-maintenance-23 | UNAVAILABLE. No trustworthy complete original was found in the known project archives. |
| r5-maintenance-24 | Verified. The manifest-scoped rollback contains all 559 manifest members plus manifest.json. Decompression and SHA-256 comparison verified all entries without replacing any installed files. |

See artifacts/ROLLBACK_INDEX.md and artifacts/r5-maintenance-24-verified-rollback/verification.json. Installed maintenance-24 remained 559/559, with no binary, settings or session changes.

### r5-maintenance-26 — Patrol and client lifecycle

In-place Release x86 maintenance revision. Package verified 559/559 before startup and the verified maintenance-24 rollback remains available. Patrol timeout no longer closes the Agent socket. Eligible ordinary Patrol can settle locally without promoting an estimate to server position, and retired client exit notices cannot affect the replacement. Live Agent Ready and automatic combat in Kirk were observed. See the development checkpoint for the bounded verification window.

### r5-maintenance-27 — optional Patrol timeout

Installed manifest verified 559/559, with verified selective rollback to maintenance-26. Unresolved Patrol stays fenced in the existing run and resumes on suitable evidence. Live Ready and credited combat in Kirk were observed. A separate target-switch cancellation timeout stopped Training before a late B074 EXITED, so uninterrupted live operation remains open.

### r5-maintenance-28 — native attack cancellation

Published in-place, verified 559/559 before launch, with verified selective maintenance-27 rollback (10/10). Target changes keep one native cancellation pending until current-Agent B074 exit. The live run reached Ready, confirmed delayed cancellation, and continued to accepted attacks and a credited kill without restarting Training.

### 2026-11-15 — OpenCode operational baseline

The live installation runs newer OpenCode Core/Training binaries with release metadata still labelled maintenance-29. This is a mixed package, not a published maintenance-30. Working project source matches 408/408 relevant PDB documents; installed source archive matches 398/408. Manifest 552/559 during the session. The short existing log sample shows ongoing combat, and the saved training region remains 20815. Preserved current runtime and source; verified the development snapshot and maintenance-28 selective rollback. See the checkpoint for the exact packaging and rollback discrepancies.


### 2026-11-15 — Buffing and Night Fang maintenance readiness

The operational installation still carries r5-maintenance-29 metadata and the newer OpenCode Core/Training binaries. Its 11-file selective rollback matches the live files. Prepared but did not install one integrated maintenance-30 overlay at artifacts/r5-integrated-staging-20261115-150701. Release x86, focused wire and stale-dose probes passed. The projected 559-entry manifest and 52 refreshed source-archive entries were verified. Live cutover and acceptance are outstanding; see DEVELOPMENT_CHECKPOINT.md for the documented training sector boundary and the still-unattributed historical PendingRequest.


### 2026-11-15 — r5-maintenance-30 operational baseline

Installed in the original r5 folder. Package manifest 559/559 before launch; DLL-linked source archive 435/435 documents verified across Core, Training and Protection. Actual pre-cutover selective rollback 11/11. TheOnly settings and shortcut preserved. Live Agent Ready, automatic Training, Life Turnover registration, accepted attacks, confirmed kills, target switches, and continued combat after Patrol. One natural Night Fang revival and actual summon confirmed. The first Divine skill of mercy lacked registration and was deferred without stopping Training. See DEVELOPMENT_CHECKPOINT.md for timestamps, counts and the source archive hash.

Follow-up through 15:22:41: Divine skill of mercy 34163 retried automatically at 15:22:24 and received B070 plus buff registration. Continued training recorded 28 accepted targeted player attacks, 28 credited kills and 21 target switches in total, with no stop or Agent disconnect and only the original one revive request.


### 2026-11-15 — r5-maintenance-31 operational baseline

Installed in the same r5 directory with manifest 559/559, corresponding DLL-linked source documents 435/435, and exact maintenance-30 selective rollback 7/7. Live Ready, Auto Start, both native buff registrations, Patrol local settlement, natural Night Fang revive/summon, and continuous combat were confirmed. No change to TheOnly profile, saved region 20815, or shortcut. The stale Fellow Cure path passed the focused Offline probe and awaits a naturally occurring equivalent live event. See DEVELOPMENT_CHECKPOINT.md for window and identifiers.


### 2026-11-15 — Fellow HP compatibility maintenance readiness

Maintenance-31 remains the operational baseline. Prepared but did not publish maintenance-32 in artifacts/r5-maintenance-32-fellow-level-staging-20261115-175015. Only the Fellow HP selection and its probes changed. Release x86, all 15 native item definitions, focused selection and anti-duplicate checks passed. Projected package 559/559, archive/build source matches 435/435, and selective rollback to maintenance-31 is 7/7. Night Fang level 130 had compatible Lv. 7 potion stock; the currently saved training sector 18769 and all live settings were preserved. No Cure event was verified live.


### 2026-11-15 — r5-maintenance-32 operational baseline

Published in-place with installed package 559/559, archive/PDB source verification 435/435, and verified rollback to maintenance-31 7/7. TheOnly profile and shortcut preserved, region 18769 (radius 100). Agent Ready, Auto Start, registered Life Turnover, accepted attacks, credited kills and target switching confirmed Live. Night Fang was already active at level 130 and participated in combat. HP compatibility and Cure remain Offline verified only; no attributable natural requests in the brief validation window.


### 2026-11-15 — r5-maintenance-33 operational baseline

Published in the same r5 with installed manifest 559/559, linked Core archive sources 358/358 and verified rollback to maintenance-32 7/7. Region 18769 and the exact TheOnly profile were preserved. The self-cure item can no longer block independent in-camp combat once the original debuff has cleared under the tested conditions, while the unknown item result remains fenced. Ready, Auto Start, buff registration, confirmed kills and Night Fang revival/summon were observed Live. The stale player-cure scenario was verified Offline only.
