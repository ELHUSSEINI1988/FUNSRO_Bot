# Sequential validation — Inventory Sort live readiness — 2026-10-29

Status: **CANDIDATE / AWAITING LIVE AUTHORIZATION**, not final stable acceptance.

Inspected checkpoint, Sort report, latest release report/acceptance state, git status/diff and source version. Latest source/build2.11.1; no version bump. Existing working-tree/DPI/General changes preserved. Current process20520 runs2.11.1-Release; native window inventory identifies TheOnly. No InventorySort-Test instance is running. No window input/session closure/login/live Sort/Training performed.

Reviewed proven ten-move limit, callback ordering, state verification, cancellation/timeout and atomic finally cleanup. Existing15 tests remain valid; reran only those15 after adding necessary observability. All PASS, including31 sequential merges and delayed real AwaitCallback650ms. Isolated MSBuild0errors/0warnings. No sorting algorithm rewrite in this stage.

Added bounded per-operation Notify evidence in CharacterInventory.Sort: random run identifier, sequence, source/destination slot, amount, monotonic tick, matched acknowledgement result; final verified loop status and explicit lease-release event. No credentials, raw packets, keys or full memory dumps. A matched ack alone is not completion: InventoryStackSort still verifies exact expected inventory state and no remaining mergeable pairs. Logging goes through existing Log plugin; persistence/filters must be confirmed in the approved test session before starting. Logging disabled cannot be treated as evidence.

Build: `dist/FunSRO-2.11.1-InventorySort-Test/FunSRO Bot.exe`.222 manifest entries verified; empty public User; package structure/icon/license/source audit PASS. Corresponding source updated. No new outer release ZIP and no current-release overwrite. Core SHA256: A1BFBD372C094EEA468424BF278120806077B283B1F85F0C9ADBCCE20D636E6F.

Protected CombatEvidence/Attack/Target/Buff source matches the pre-existing isolated build snapshot. Online update defaults remain disabled. Previous account-isolation/update tests are preserved evidence; not rerun since those components did not change. This is source comparison, not new live combat acceptance.

## Prepared single-trial procedure

Only ExpBase is proposed; TheOnly remains untouched. There is no safe connected ExpBase on the test build established now. Proposed approval must explicitly include one separate ExpBase login if needed; no current session will be closed and no TheOnly credentials copied. Use existing separate ExpBase profile with Training/autostart/autosort disabled verified before connection; if this cannot be established without changing saved settings, stop and request the specific adjustment rather than silently editing profiles.

Before one manual Sort: verify test EXE/Core hashes/PID, ExpBase/Ready, Training stopped, no exchange/shop/VIP/pet transfers/competing inventory action. Record the complete normal-inventory slot/item-id/amount baseline and totals, equipped slots and mergeable pairs via native data/UI without authentication data. Confirm existing log enabled. If visual UI cannot expose a full verifiable baseline, do not proceed under an assumption.

Approved action is one existing stack-only Sort, not Smart Organize. No sell/drop/storage/pet transfer/Training/combat. Correlate Request/Response/Result/LeaseReleased, verify quantities/equipped items remain consistent and no mergeable pairs remain, confirm Ready retained. Failure/timeout => stop safely, preserve evidence, no retry or close. If there are no mergeable pairs, report a no-op; do not claim a31-move live trial or manufacture stacks to produce one.

Readiness JSON: `artifacts/InventorySortValidation/readiness.json`. Logs: `artifacts/inventory-sort-validation-build.log`, `artifacts/inventory-sort-validation-tests.log`, `artifacts/InventorySortValidation/package-audit.log`.

## Later acceptance tasks retained

125% physical DPI was previously observed and Training overlap fixed in the saved source/candidate;150% was user-reported but not independently captured/validated. Restore100% remains unverified in that prior sequence. Older structured release-acceptance fields saying125% never tested are historical/stale; they must not override the actual125% evidence or imply final approval. No Windows scale change occurred in this stage.

After successful approved Sort, continue outstanding branding/tray/EN-AR/DPI review and finalization. No STABLE ACCEPTED until essential live/DPI evidence complete. Current Release ZIP and2.11.0 rollback are preserved; AGPL/FunSro/RSBot attribution unchanged. Reference FunSro, old FunSRO, client/server/SQL untouched. Baseline2593e8e, existing edits and Clientless24/24,14/14,46/46 preserved.
