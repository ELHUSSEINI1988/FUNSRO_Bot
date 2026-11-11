# FunSRO Bot product baseline

## Official Daily RC — ContinuousTrainingRecovery — 2026-11-11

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
