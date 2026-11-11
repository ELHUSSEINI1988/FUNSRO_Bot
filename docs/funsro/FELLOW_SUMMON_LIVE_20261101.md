# Fellow Pet — one authorized live summon PASS

2026-11-01 Asia/Kuwait. Product0.1.0-beta.3 / engine2.11.1; working tree and HEAD2593e8e retained. User explicitly resolved conflicting instructions in favor of TheOnly and authorized close/reopen. No repeat summon or new revival allowed.

## Preparation / session isolation
Read checkpoint and FELLOW_SUMMON_DIAGNOSIS_20261101. Verified235 hashes of PetSummonGuard base. Original TheOnly26564/client6660 identified by exact executable/parent; UI Ready and START BOT observed before closure. AltF4 closed bot normally and saved settings; only its verified remaining client6660 ended. No second same-character session opened. Original profile files never edited; all original *.rs hashes match afterward.

Independent private Validation/TheOnly-SummonOnce fixture uses opaque existing encrypted account store, never plaintext credentials in source/arguments/logs/package. Disabled saved StartBot, Revive, AutoSummon, training-place item uses, HP/MP/pet recovery and AutoSort. Initial fixture used an unused AutoSort key; detected actual checked UI, then disabled the native AutoSort checkbox in PRIVATE profile only before any pet request. No Inventory Move/Sort trial. No original settings changed. Launch preparation hit a reserved PowerShell HOME variable before Start-Process; corrected variable name, no login consumed by that syntax/runtime preparation failure. Actual candidate login submitted once, --single-login, Ready06:08:03. Active test app4068/client24324, isolated artifacts/PetSummonLive/Candidate; source release binaries not overwritten.

## Narrow instrumentation required for manual native Use
The existing diagnostic coordinator logs automated submissions, but invoking it requires Training running and could revive a second pet. Instead retain native Inventory Use, with only optional pet metadata tracing and readonly context-menu preflight. Core ItemUseEvidence.TracePetUse records slot/item/model/level/state/ticks for native pet uses and correlated B04C result; no wire bytes changed, no general command channel, payload dump or authentication logging. InventoryItem.Use invokes this metadata tag for pets; Inventory context opening logs read-only readiness/material/busy state. No packet, combat, login or summoning algorithm changed this task. Additional tests36/36 plus affected Reverse34/34 PASS; MSBuild Core/Inventory/probe PASS. Prior Pet15/Inventory19 and full-build acceptance retained; no navigation/stability repeat.

## Preflight and one request
06:09:26: petSlot55, item41181 Night Fang, RefCharID/model41225, level116, stateActive from fresh server inventory, ReadyTrue, InActionFalse, SortingFalse, PendingItemUseFalse, FellowActiveFalse, HP materialTrue, TrainingFalse. No revive required. SourceSlot is native request identity; summon packet has no live pet UniqueID field. Hidden server cooldown/restriction cannot be asserted from client state alone; no native busy/pending condition existed, and there was no preceding item use in the new session.

06:09:36 native Inventory context Use clicked ONCE:
- Request704C: sourceSlot55; monotonic tick55813515.
- ResponseB04C: Acknowledged; tick55813578; latency63ms. No rejection/ErrorCode.
- State3040: same slot55/item41181/model41225, Active->Summoned, revision1, tick55813734;219ms after request.
- Fellow116 icon and health panel appeared in FunSRO. Original SROR client pet portrait/HP indicator visible (native Job Mode displays the character job alias, while server-loaded FunSRO identity is TheOnly). No claim that every render-model angle was inspected.
- Subsequent readonly preflight06:12:35: Summoned/revision1, FellowActiveTrue, pendingItemUseFalse, InActionFalse, TrainingFalse. No second request.
- Final actual UI shows Fellow70592/70592, healthy character, Connected Ready, START BOT; no worker/Training was started, so a new Stop-during-operation test was NOT exercised. Native Use had already completed; stopped state and connection retained.

## Quantities / evidence
Stone of ResurrectionLv6:424->424 (zero stones consumed). Water of LifeLv6:193+500+500 unchanged; HP1253 and MP1996 unchanged; no revive requests. Exactly one tagged704C request and one acknowledgedB04C, one destinationSummoned update in the isolated session. Gold/SP stayed fixed in UI captures. Fellow health recovered while idle; no potion-use request issued by this trial. No training/combat/sell/store/drop/navigation initiated.

Artifacts: artifacts/PetSummonLive/live-evidence.log, live-result.json, summoned-in-bot.png, summoned-native-client.png, final-stock-and-ready.png. Private account fixture and full auth logs remain outside distribution. Exact prior ErrorCode still unavailable; do not invent it from this successful response.

## What this proves / does not prove
LIVE manual native summon succeeds on TheOnly with an already-alive pet and quiet, isolated preflight. No blanket incompatibility, wrong opcode or permanent server restriction is established. Native packet matches reference; no packet fix justified. Historical failure occurred with same-second buff/item activity; this remains a plausible timing/contention difference, NOT a proven decoded server rejection cause. One successful isolated manual summon cannot prove the whole automatic Revive->state->Summon pipeline, nor causally attribute success to its new gate, because that coordinator stayed disabled. No further live request authorized or performed.

## Delivery / state
Final independent folder dist/FunSRO-Bot-v0.1.0-beta.3-PetSummon-LiveValidated-20261101: public User empty, current corresponding source/AGPL notices/guide/manifest retained. No version increment or active-file replacement. Prior PetSummonGuard remains rollback. TheOnly left Ready with summoned Fellow and Training/AutoRevive/AutoSummon disabled only in the isolated fixture; original settings retained for normal use. ExpBase not logged in or touched. Keep BETA until complete automatic recovery/spawn and remaining product acceptance are verified. No original server/SQL/client/reference FunSro/old FunSRO changes.
