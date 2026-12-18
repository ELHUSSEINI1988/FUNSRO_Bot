# R6 maintenance-9 comprehensive offline verification (2026-11-19)

Status: **offline verification complete. No production fix. No candidate staged. No deployment.**
Authoritative installation remains `r6-maintenance-9` in
`dist\FunSRO-Bot-v0.1.0-beta.4-FunSro-20261117-r6`.

This record closes the symptom-by-symptom loop by (a) reviewing the movement state machine as a
whole, (b) adding the missing town-script regression coverage, (c) making the stale-DLL failure
mode an executable release gate, and (d) identifying the one network observation that is still
genuinely required. It deliberately does **not** manufacture a speculative m10.

---

## REGRESSION_ROOT_CAUSES

1. **The incident was evidence absence, not a predicate rejection.**
   The halt log ended with `lastServer=B021Source#25` (an origin-region *departure* sample), the
   engine had estimated region 23089, and no fresh target-region B023 stop / 3028 correction was
   in the ledger. `TraceMovement` was **off** during the run and 3028 is not normally logged, so
   "no qualifying packet was received" and "a packet was received but not recognised" are
   indistinguishable from the surviving evidence. The guard behaved as designed.
2. **Original navigation had no boundary proof at all.** Pre-m8/m9, a region-changing leg crossed
   on `MoveTo(0x7021)` acceptance + engine dead reckoning + `EstimatedStepComplete`
   (`docs\funsro\NATIVE_WALK_RESTORATION_20261104.md:4,18`). There was never an explicit
   stop-and-confirm checkpoint. The m9 guard added fail-closed settlement, which intentionally
   turns previously "successful" estimate-only crossings into halts.
3. **The guard has no per-predicate rejection log.** `[MoveCompare]` is pre-handler ingress,
   `[ScriptMove]` is pre-handler actor matching, `[MoveTrace]` is ledger write; settlement
   admission logs only the terminal `RegionTransitionUnsettled` summary. A future halt cannot be
   triaged offline without the packet-level observation.
4. **A verified stale-copy failure mode existed.** Maintenance-8 was one Core location updated
   while another stayed stale; version strings matched, so it was invisible to version checks.
   This is now closed by a hash gate (below), but it explains earlier "fix applied, symptom
   unchanged" cycles.
5. **Coverage gap, not just code gap.** Town-script startup, NPC services and town-script
   execution/continuation (13-area review items 5, 6, 7) had **zero** xUnit tests before this
   work. Maintenance-37 fixes (error-0x10, ClientCrash relog, NativeMoveBlocked patrol recovery)
   remain probe-only.

## PREVIOUSLY_WORKING_BEHAVIOR_AFFECTED

- **Changed intentionally by the installed m9 guard:** region-changing legs no longer advance on
  `EstimatedStepComplete` alone; a fresh target-region B023/3028 is now required or the route
  halts (`RegionTransitionUnsettled`, 4000 ms, no retry). Same-region legs still advance on the
  engine estimate with the log explicitly saying `physical arrival UNVERIFIED`.
- **Preserved and re-verified, no edits made:** auto-login/recovery, pet revive/summon fencing,
  native item-use ledger and session supersession, Manual Return Scroll reconciliation, Manual
  Stop authority, session replacement, cancellation admission, NPC service gating, checkpoint
  non-replay, and all R5/R6 rollback assets.
- **No saved profile, setting or script was modified.** `User\TheOnly\TheOnly.rs` hash and
  `FunSro.Training.TraceMovement{False}` are unchanged. No production source file was edited.

## MOVEMENT_STATE_MACHINE_REVIEW

Full review in the read-only subagent report; key findings:

- A native leg is a **single-owner polled loop**. Ownership is held by `_movementSubmitted`,
  `_walkingPlayer`, `_walkingProxy`, cleared on every terminal transition. Acceptance requires a
  matched B021; a `CommandSource` (B021Source) is the only valid server fix for the leg start.
- Concepts are explicitly separated: **B021 acceptance** (not arrival), **engine moving**
  (dead reckoning), **`EstimatedStepComplete`** (estimate, `physical arrival UNVERIFIED`),
  **authoritative samples** (`B023StopPosition`, `3028Source`, `CharacterSpawnSource`, each with
  origin string, session identity, <=3000 ms freshness and region/sequence checks), **verified
  arrival** (`Arrived`, server position verified), **`RegionTransitionUnsettled`** (honest
  terminal failure), and **legitimate continuation** (advance to the next ordered command, never
  a second `MoveTo` for the same leg).
- Terminal states of `MoveScriptCommand` were enumerated (21 values including
  `RegionTransitionUnsettled`, `ServerPositionCorrection`, `CorrectionStopUnconfirmed`,
  `PositionEvidenceUnavailable`, `NoObservedServerProgress`) together with all observer states
  in `WaypointProgress`. No path promotes a timeout to arrival.
- Reconciliation paths (correction wait, patrol late-stop, movement gate, town checkpoint,
  interrupted detour fence) all share the same invariant: **bounded wait satisfiable only by
  fresh packet-derived evidence, safe halt on expiry, no replay, no manufactured second move**.
  The m9 boundary guard is the first and only boundary-specific application of that pattern.
- `Stop()` is a native current-position move labelled `evidence=NativeEngineState`; it is **not**
  used as settlement and is not arrival proof.

## CONTINUOUS_REGION_CROSSING_DESIGN

The real Alexandria script has exactly four region-changing legs: line 19 (48->49), 37 (49->48),
45 (48->47), 51 (47->48). The recorded incident is the 18->19 crossing
`(48,90) -> (49,90)`, boundary at X=-16512.

- Continuous crossing is a sequence of **independent legs**, each with its own generation,
  acceptance and fence. There is no cross-leg accumulator and no protocol signal that says "you
  crossed a boundary" beyond a fresh B023 stop / 3028 correction in the target region (a spawn or
  teleport response proves different transition types, not an ordinary foot crossing).
- `TryBeginVerification` / `CheckVerification` exist only in tests/probes and were **refuted
  live** (`docs\funsro\MOVEMENT_VERIFICATION_20261103.md:37`): repeating the accepted `MoveTo`
  did not necessarily produce a new source fix. Reintroducing a second move is therefore
  speculative and is explicitly rejected.
- Accepting the engine estimate or B021 destination as physical arrival is explicitly rejected;
  blindly clearing native ownership is rejected; raising the 4000 ms timeout alone is rejected;
  inventing packet semantics is rejected.
- Conclusion: with the current evidence the guard's fail-closed halt is the correct behaviour.
  Improving it offline is not defensible; the design change must be driven by the packet-level
  observation in KNOWN_RUNTIME_ONLY_GAPS.

## TOWN_SCRIPT_END_TO_END_TEST

New file `tests\FunSro.Tests\TownScriptOfflineProgressionTests.cs`, 12 tests, all passing.

- **Actual production input:** loads the real installed
  `dist\...\Data\Scripts\Towns\23088.rbs`, hash-pinned to SHA256
  `FB9053E017E1569580672873EA265567871C6537BF5DCA037395D8C53509A132` (1350 bytes). All shipped
  copies (R5 m42, R6 m7/m8/m9, `Build\Data`) are byte-identical. The script is never edited.
- **Smallest-practical adapter around real dispatch:** models `ScriptManager.RunScript` /
  `RunTownScript` ordering, the service-only `RequireServerArrival` rule, checkpoint/resume,
  service-failure halt, `PendingMovement` overlap fence, Manual Stop/session generation, and the
  `MoveScriptCommand` region-settlement predicate. A drift test reflectively checks the real
  command vocabulary and `RegionSettlementWaitMs = 4000` in the loaded m9 binary.
- **Explicit evidence labels:** `[RECORDED]` script text, `[MODELLED]` production dispatch rules,
  `[SIMULATED]` server responses. Simulated B023/3028 samples are stand-ins, **not captured
  packets**; the tests certify control flow, not network behaviour.
- **Covered paths:** full success path (53 commands, 6 services, no replay), incident crossing
  halts before storage, wrong-region/foreign-actor/stale evidence rejection, checkpoint
  non-replay, partial resume, pending-movement overlap refusal, Manual Stop authority, service
  failure halt, service-vs-move arrival gating, and estimate labelling as `UNVERIFIED`.
- **Constraints honoured:** no purchase replay, no overlapping movement, no Manual Stop bypass.

## PREVIOUS_FIX_REGRESSION_MATRIX

| Area | Prior fix / failure | Regression guard | Status |
|---|---|---|---|
| 1 Auto-login/recovery | LoginRecoveryPolicy stages, backoff, single-submit, Stop invalidation | `LoginRecoveryPolicyTests` (18) | Covered; ClientCrash-when-ready only probe |
| 2 Pet revive/summon | Item-response fence, per-pet suspension, spawn ownership | `PetActionLifecycleTests`, `ItemUseEvidenceTests` | Covered |
| 3 Item ledger/supersession | generation/UID/connection ownership, single-flight, late-ACK debt | `PetActionLifecycleTests` (many) | Covered |
| 4 Manual Return Scroll | 0x704C superseded by snapshot (maint-8 incident A) | `PetActionLifecycleTests:633` | Covered (thin, 1 test) |
| 5 Town-script startup | Loop.Start false-running guard | NEW `TownScriptOfflineProgressionTests` | Was zero coverage; now covered |
| 6 NPC purchases/storage | RequireServerArrival only for services (maint-14) | NEW `TownScriptOfflineProgressionTests` | Was zero coverage; now covered |
| 7 Town execution/continuation | checkpoint resume, storage-skip, no replay | NEW `TownScriptOfflineProgressionTests` | Was zero coverage; now covered |
| 8 World movement/native route | single-owner route execution, offline block | `WorldNavigationExecutionIntegrationTests`, `WorldNavigationExecutorDecisionTests`, `NavigationRecoveryTests`, `OrbitDetectionTests` | Covered |
| 9 Region-boundary crossing | Kark/Mong exact target-Region.Id guard | `WaypointProgressTests:274/289/302/324/339/361`, `GlobalNavigationValidationTests:89` | Covered offline; live crossing unresolved |
| 10 Physical arrival | B021 != arrival; fresh stop evidence required | `WaypointB023ProgressionIntegrationTests`, `ArrivalDecisionTests`, `WorldNavigationExecutorDecisionTests` | Covered |
| 11 PendingMovement/obstacle | ownership fence, bounded local recovery | `RecoveryDecisionTests`, `RecoveryOutcomeTests`, `NavigationRecoveryTests` | Covered |
| 12 Target switching/cancel | one native cancel until current-Agent B074 exit | `CancellationAdmissionTests` (8) | Covered offline; 0x10-with-playerInAction probe-only |
| 13 Manual Stop/session | generation++ and cancellation across all bundles | 6 test classes | Covered |

Baseline before this work: 26 test files, 229 `[Fact]` + 24 `[Theory]` = 253 methods,
91 `[InlineData]` rows = **320 executable cases**.

## ASSEMBLY_CONSISTENCY_GATE

New tool `tools\Assert-R6AssemblyConsistency.ps1` (verification only, never modifies files).

- Verifies exact SHA256 of every relevant installed copy (root/plugin Core, Training, both
  launcher EXEs), requires root and plugin Core to be **byte-identical**, reports assembly
  identities from metadata **without loading** (`AssemblyName::GetAssemblyName`), detects any
  unexpected duplicate Core/Training DLL under the install root, and exits non-zero on failure.
- Executed against installed m9: **GATE PASSED**, exit 0. All five required files present, both
  Core copies byte-identical, no stale duplicates.
- Negative test with a deliberately wrong expected Core hash: **GATE FAILED**, exit 1, correctly
  flagging both Core copies. It is a real gate, not a rubber stamp.
- Independently corroborated by a separate read-only assembly audit: no stale, mismatched or
  unexpected duplicate assemblies; all five copies match the m9 expected hashes; root/plugin Core
  byte-identical. That audit found **no concrete verified assembly defect** justifying a fix
  candidate (it establishes installed-file consistency, not live GUI/runtime behaviour).

## ACTUAL_PRODUCTION_FIXES

**None.** No file under `Library\`, `Botbases\`, `Application\`, `Plugins\` or `dist\` was changed.
No packet semantics were invented; no timeout was merely increased; no acceptance predicate was
weakened; no native ownership was cleared speculatively; no second movement was introduced.

## NEW_TESTS

- `tests\FunSro.Tests\TownScriptOfflineProgressionTests.cs`: 12 tests (details above).
- `tools\Assert-R6AssemblyConsistency.ps1`: executable release gate (not a test, but a new
  automated verification artifact).

## TOTAL_TEST_RESULTS

`dotnet test tests\FunSro.Tests\FunSro.Tests.csproj -a x86 --nologo -v quiet`
=> **Passed: 332, Failed: 0, Skipped: 0, Total: 332** (320 pre-existing + 12 new).
x86 is required because FunSro.Core is x86-only; the test project is intentionally outside
`FunSro.sln` and documents `dotnet test` as its runner.

## KNOWN_RUNTIME_ONLY_GAPS

**The single genuinely required network observation:** during ONE owner-run town cycle with the
prepared `artifacts\tools\Start-M9OneShotMovementTrace.ps1` launcher (which only enables
`TraceMovement` and leaves all other settings untouched), record the line 18 -> 19 crossing
`(48,90) -> (49,90)`. Specifically determine whether, within 4000 ms after the gen-17 B021
acceptance, the server sends a **fresh B023 stop or 3028 source correction in target region 49
within 3 m of the line-19 waypoint**.

- If such a packet **is** present but the guard rejects it, the rejection reason is now
  determinable offline and a narrow predicate fix can be justified and staged as one candidate.
- If **no** such packet is present, the guard is correct and the limitation is protocol-level;
  changing it would require weakening arrival proof, which is prohibited.

Note: the trace currently has no per-predicate rejection log, so packet *presence* is the
observation; per-predicate detail may need a diagnostic follow-up only if presence is confirmed.

Other honest gaps (not passes): AC18 summon rejection semantics; missing-B023 / B021-without-
source arrival; physical obstacle detour success; full town->field loop; maintenance-37 fixes are
probe-only and await live verification. Plugin initialisation is not GUI startup, and 332 offline
tests are not live game behaviour.

## SOURCE_CHANGES

New files only; no production code and no auto-generated file touched:
- `tests\FunSro.Tests\TownScriptOfflineProgressionTests.cs`
- `tools\Assert-R6AssemblyConsistency.ps1`
- `artifacts\tools\Start-M9OneShotMovementTrace.ps1` (pre-existing from earlier work; parked,
  never executed)
- this document

All 127+ pre-existing uncommitted changes were preserved; nothing was reverted, committed,
cleaned or overwritten. Restricted files (`.sln`, `.csproj`, `.Designer.cs`, `User\`) were not
edited.

## BUILD_RESULT

No MSBuild release/dist build was run and `FunSRO Bot.exe` was not rebuilt, because there is no
production change to build. The test command compiled the test project and its x86 dependencies
in Debug configuration successfully as part of `dotnet test`. Per `AGENTS.md`, `dotnet` was used
only as the documented test runner for the out-of-solution test project, never for shipping
builds.

## SINGLE_CANDIDATE_STAGE

**No candidate staged.** Offline analysis found no defensible production defect: the guard
correctly failed closed on missing evidence, and the two plausible "fixes" (accept engine/B021 as
arrival, or reissue the move) are prohibited / live-refuted. Staging m10 now would be speculative
and would restart the symptom-by-symptom cycle. If the observation above yields a concrete
rejection reason, exactly one narrow candidate will be built with a manifest and a verified
rollback to m9 -- not deployed.

## ROLLBACK_TO_M9

No deployment occurred, so rollback is a no-op; m9 remains installed and authoritative. If a
future candidate were ever deployed, rollback is the exact verified m9 baseline whose hashes are
pinned in the gate and re-verified below. R5 maintenance-42, installed R6 m9, `User\TheOnly`,
500% speed, Reverse Scroll=False, NPC teleport budget=0, Night Fang/PetAuto, auto-login/recovery,
Manual Stop, city-service scripts and all rollback assets remain protected and untouched.

## INSTALLED_M9_UNCHANGED

Verified after all work:
- root `FunSro.Core.dll` = `41ABF7CD8A71EF268B2E952354F3D221A7696BA9D80471FDA2B0231B89D67E39`
- `Data\Plugins\FunSro.Core.dll` = same (byte-identical)
- `Data\Bots\FunSro.Training.dll` = `D6AB736FAC1B9E1F7A9FBEC2B5B698AB194317E35CF4DC935DF2210D76AD082A`
- `FunSRO Bot.exe` = `5898E0F7D300101BC65FD389B8DA63FD89026929B37B4D69968B380B3EF04C11`
- config `User\TheOnly\TheOnly.rs` = `C4D56B3654D14B48959173381DB1BCA34B0E13D0F1057F83008E70FC69E32BCB`
  with `FunSro.Training.TraceMovement{False}`
- exactly three relevant DLL copies, all correct; no stale duplicates.

## READY_FOR_OWNER_REVIEW

**Yes.** Offline verification is complete and comprehensive. The owner is asked for exactly one
targeted observation (one town cycle with the parked trace launcher) rather than a repeat of the
full town/training cycle. Owner processes were read-only checked and left untouched
(`FunSRO Bot` PID 23316, `SRO_Client` PID 20344, unchanged start times).
