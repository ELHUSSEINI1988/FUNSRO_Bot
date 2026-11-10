# FunSRO Bot product baseline

## Official Daily RC — ReturnCorrection PatrolGuard — 2026-11-10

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
