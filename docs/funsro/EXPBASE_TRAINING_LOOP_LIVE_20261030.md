# ExpBase native Training Loop — actual LIVE cycle — 2026-10-30 (UTC+03)

## Outcome
PASS for a supervised native navigation/town-service-selection/return-to-field/resume/Stop cycle, on the existing ExpBase connection. NOT a combat, automatic low-supply trigger, purchase, paid repair, or continuous unattended-hunt acceptance.

No product code or binaries changed. No Recovery/UI tests repeated, no new login/restart/UAC. Used existing bot14620 and owned original client27200. TheOnly19360/client23360 retained their original start times and received no input.

## Independent configuration and route
Created private character configuration ExpBase_LoopValidation.rs beside ExpBase_FirstTraining.rs, copying only this ExpBase character's settings. Original FirstTraining hash before/after remains F7B61CFB13491B5826395E256C197B17A981A2BE5C4D1333374350BD54398D1B. No other account store copied/read. The new file is NOT included in a public distribution.

New configuration retains learned attack952/imbue1385, center24488/offset1118,1728,-51.88369 = GrasslandX6447.8Y748.8, radius15. Mount/speed drug/walkback buffs/AutoRoute disabled. Reverse enabled, LastRecall destination1 (native UseTo destination2). Existing HP/MP protection retained. Shopping enabled with ALL five purchase groups empty, sell/store lists empty, pet transfersFalse, RepairFalse, inventory AutoSortFalse. Thus vendor/storage selection is exercised without spending gold, moving stored items or buying supplies. No guessed coordinates, NPC IDs, skills or packets.

The old field-only FunSRO.Training.BoundedTrial remainsTrue in its original profile. In the separate loop profile it isFalse so its <=3m initial-center/<=15m travel/45s field-only trial does not incorrectly prevent town travel. This is a supervised separate configuration, NOT weakening original field trial or silently creating an unattended bounded watchdog. Agent observed the run and explicitly stopped it from the normal UI; no new automatic timer is claimed.

Town route is the existing Data/Scripts/Towns/25000.rbs:60 recorded move points; maximum consecutive segment19m; storage, stable, armor, smith, potion, accessory stations. Previously only statically audited; this run successfully traversed it through the native LoopBundle/ScriptManager. Field transport used native Reverse to the previously proven recall location, checked again after arrival. No straight-line route invented between city and field.

## Actual timeline
- Initial city: ExpBase50, JanganX6453.8/Y1030.5, Ready, HP5984/5984 MP1911/1911, Gold2,027,280. Training stopped. Return46 and Reverse5.
- Native Inventory UI Reverse LastRecall used ONCE for initial field preparation. Loaded at16:40:14; Reverse5->4. Actual GrasslandX6447.8/Y748.8 confirmed. No new login.
- Character reload refreshed native configuration selector; selected ExpBase_LoopValidation at16:43:31. No need to replace binaries or restart the client to load new configuration.
- START BOT explicitly invoked by agent under current user authorization around16:43:57. Training continued past old15s field-test stop. No nearby qualifying monster/attack evidence observed; this is not combat success.
- Native Inventory UI Return used ONCE while Training remained running; Return46->45. This is a MANUALLY initiated return trigger, NOT a claimed automatic low-potion/full-inventory trigger.
- Town character load16:45:16.
-16:45:22 native Loading town script.
-16:45:27 storage step;16:45:28 server-driven storage load found4items. No storage item transfer requested (empty filters); no names/contents recorded in report.
-16:46:01/12/17/47/53 native vendor stages. 'Purchasing items...' is the inherited generic command log; it does NOT imply a purchase. Empty purchase groups and unchanged gold/inventory confirm no purchase occurred. Per-NPC raw acknowledgement packets were not separately captured; success is supported by native confirmed-selection call flow and script completion, not an invented network trace.
-16:47:10 native LoopBundle automatically consumed one Reverse4->3 after successful town script.
-16:47:12 native teleport complete: 'Teleport succeeded; resuming Training.' Actual fieldX6447.8/Y748.8, bot still running. No agent input was used to restart Training after town travel.
-16:48:18 STOP BOT explicitly invoked. Log source FunSro.Views.Main.btnStartStop_Click, running=True, then stopped. Same bot/client and connection retained; UI Ready/START BOT. Original game independently showed ExpBase50 in GrasslandX6447/Y748 with full HP/MP. No repeated cycle started.

## Inventory and session validation
Authoritative Inventory.Validation snapshots15:43:16 (last pretask snapshot) vs16:47:12:43 slots before/after. ONLY differences: slot17/ref41132 Reverse5->3 (one preparation use + one automatic loop use); slot20/ref24640 Return46->45. All other slot/item/count triples identical. Gold2,027,280 unchanged, skill EXP105,964 unchanged, HP5984 MP1911 full at end. No sale/storage transfer/drop/extra speed drug/repair hammer use. Verified ledger artifacts/TrainingLoopResume/live-ledger.json. First ledger extraction attempt incorrectly indexed a scalar PowerShell string; extraction corrected using an explicit array and exact snapshots; no product or inventory operation retried.

## Evidence and remaining limits
Artifacts: live-loop.log, live-ledger.json, processes-after.json, loop-stopped.jpg, ExpBase-field-after-loop.jpg. Real original-client screenshot independently matches bot field coordinates. Earlier LoopStop9 Offline regression retained; not repeated here because no source change. Profile preparation verified exact native key values. No rebuild/new version/new release ZIP needed for configuration/live validation only.

Proved: configured field Training stays active, manual Return while active, actual city arrival, existing recorded town route, safe NPC/storage selection with zero transactions, automatic Reverse/arrival gate and Training resume, explicit Stop without disconnect.

Not proved: combat during this run (no target), natural automatic return condition, actual supply replenishment/paid repair, many-cycle stability, Stop while actively walking, and unattended continuous hunting. A future test should use a known currently populated safe field location and a tightly scoped low-value supply list/return threshold; do not infer success from these empty-list service steps. Current character remains connected with Training stopped, new private loop profile selected. Prior field profile and releases preserved.
