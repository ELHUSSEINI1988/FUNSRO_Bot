# Attack target race — 2026-11-03

## Proven cause
Reviewed latest checkpoint and actual TheOnly logs without changing the session. The Daily RecoveryGuard log at 2026-11-02 21:27:52 contains System.NullReferenceException, AttackBundle.Invoke line80, Botbase.Tick line120. The protected Bootstrap stopped Training. Later 2026-11-03 logs contain periodic party-matching activity, not proof of renewed combat. Previous final response describing active Training was a point-in-time observation before this subsequent exception, not evidence of overnight stability.

AttackBundle checked Game.SelectedEntity for null, then dereferenced that mutable property repeatedly. Network despawn/death/selection events may clear it between reads, including during an imbue/cancellation wait. Existing real-DLL Offline fixture extended with concurrent selection removal reproduces NullReferenceException at old line26 (another unguarded read of the same mutable selection). This corroborates the race class; it does not reconstruct the exact live packet interleaving at line80.

## Narrow correction
Only runtime file changed this continuation: Botbases/FunSro.Training/Bundle/Attack/AttackBundle.cs. Captures target/player/connection per decision, reads the captured target instead of repeatedly dereferencing the global selection, and revalidates identities after imbue wait/skill selection/cancellation and before submitting the final attack. Deselect paths do not intentionally clear a replacement target. Existing recurring-action/one-cancel/unknown-result/session guards retained. No resetting InAction or Pending, no blind attack retry, no changes to combat evidence, skills, recovery, character settings, navigation, pet, or UI. This is not a claim of atomic synchronization across the entire networking subsystem or proof every possible stall is resolved.

Existing test file extended: tools/phase8/InstanceProbe/FunSroProbe.cs. Synthetic race uses 100000 ticks of actual bundle invocation while another thread removes/restores the selection; no network. Deterministic status-event fixtures remove/replace selection immediately before attack submission and verify no new basic attack. Existing recurring action/unknown cancel/previous owner guards remain covered.

## Results
Before: actual deployed Training DLL fails with NullReferenceException in artifacts/attack-race-before.log.
After: FUNSRO_OFFLINE_PASS checks=84 in artifacts/attack-race-after.log (focused existing engine harness; PK2 read-only; no live client launch or packets). Incremental isolated build through existing build.ps1: 0 errors, 0 warnings, 8.29s; artifacts/attack-race-build.log. No long stability or repeat Recovery/Pet tests.
Release audit PASS in artifacts/attack-race-release-audit.log. Final package has 231 manifest entries, matching hashes/lengths. Training SHA256 F596B6A030E7591BCB2F7DA0A461468346B84DE49EFB9210F83307614AF76AD8. Corrected source included in corresponding-source ZIP; AGPL/attribution retained.

Candidate: dist/FunSRO-Bot-v0.1.0-beta.3-AttackTargetRace-RC-20261103. Product version unchanged. Prior Daily RC and shortcuts retained. No active EXE/DLL replaced. Original TheOnly bot16512/client19168 remain responsive; same loaded Daily RecoveryGuard installation. No Stop/Start/login/attack/route triggered by this task. Connected/Ready/combat not freshly asserted from process responsiveness alone. Native log confirms previous automatic Training stop; do not report new live success for this patch.

Loading the new DLL requires controlled restart of the owned bot/client; deliberately not performed because current request requires preserving the session. Use existing original external User directory, not public package User. Rollback to retained Daily RecoveryGuard with same User directory after closing owned session. No Stable declaration until corrected binary is loaded and short affected live combat is verified. No reason to repeat long stability tests or previously passed unrelated checks.

## Short LIVE acceptance and Stop → Start — 2026-11-03 (Asia/Kuwait)
User expressly authorized controlled TheOnly restart and short combat including Stop/Start. Old bot16512 exited via native Alt+F4 after settings save. Owned client19168 remained; verified original executable, parent16512 and pinned process start/handle, requested graceful close then bounded5s force fallback if needed, verified exit before launching replacement. No other clients existed. No recovery/stability experiment.

Candidate bot28760, owned client20336; exact Training DLL SHA256 F596B6A030E7591BCB2F7DA0A461468346B84DE49EFB9210F83307614AF76AD8. Original external BlockedTileGuard/User reused; existing encrypted autologin used without exposing or editing credentials. Native Start Client action initially reported geometry unavailable; refreshed UI showed connection already progressing, so no duplicate click. Ready confirmed by native log at02:06:13, TheOnly126/AbundanceGround; configured original AutoStart started Training02:06:12.

First short bout: Statistics reached5 targets defeated /5 player-credited kills, training counter00:00:23. Native Stop clicked02:06:37, completion02:06:38; UI START BOT/Ready. Explicit native Start clicked02:06:51; observed Attacking and target changes; Statistics10/10 at02:07:17. Final native Stop02:07:21, completion02:07:22; final counters12/12, training00:00:53. Therefore second bout added7 actual counted kills; cumulative12/12. Stop/Start did not reset counters; no manual counter reset. End-state Ready/START BOT with same bot/client responsive, connection retained. No exception, automatic Training stop or unconfirmed cancellation in this run's log. This proves bounded combat and one Stop→Start cycle, not absence of all rare stalls.

Existing enabled native optional consumables were not changed. Logs contain rejected Trigger/Hit/Accuracy scroll uses (native backoff) and successful buff activity; do not claim zero gameplay item use. No revival stone deliberately consumed for testing. No new pet/navigation/recovery validation claim.

All captured .rs configuration file hashes before/after identical (0 changed). Both existing desktop shortcuts now target corrected candidate, retaining arguments/original externalUser. Previous shortcuts backed up at artifacts/AttackRaceLive/Rollback; prior release folders retained. Final Training deliberately STOPPED and TheOnly remains Ready. Rollback only after closing owned session, restore savedshortcut/previousexe with sameUser. Do not delete original externalUser.

Evidence: artifacts/AttackRaceLive/{phase1-running,phase1-stopped,phase2-running,final-stopped}.txt; runtime-extract.txt; settings-before.json. No source modifications or build/test repetition during LIVE acceptance. Product remains v0.1.0-beta.3 RC; limited combat/StopStart accepted, universalStable/globalnavigation not claimed.

## Daily adoption — 2026-11-03 02:09:44 +03:00
User adopted corrected candidate as current Daily RC and authorized daily Training. Same session started via native button, confirmed STOP BOT and 14 defeated targets. Left RUNNING; settings unchanged; rollback retained. No additional stability test or restart.
