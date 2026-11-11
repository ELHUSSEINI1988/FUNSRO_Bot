# Inventory Sort fix — 2026-10-29

Version discovered: source version.json and newest independent build remain **2.11.1**. Existing Release acceptance is pending; preserved working-tree DPI/General changes were included in the new isolated source snapshot, not reverted. No Inventory-specific prior report found. Baseline2593e8e preserved.

## Proven defects

- Sort button → CharacterInventory.Sort is stack merging, not SmartInventorySorter category positioning. It capped **all merge operations at10**, then logged finished even with remaining pairs. A32-single-item fixture requires31 successful merges and reproduces the early stop.
- Each MoveItem waited500ms. A650ms acknowledgement is valid in the existing AwaitCallback system but exceeds this caller's window. No live latency cause asserted.
- Auto-sort's OnInventoryUpdate ran synchronously; InventoryOperationResponse.Invoke fires this event before Proxy calls PacketManager.CallCallback. Waiting for the next move response here can block progress of packet callbacks. Worker scheduling removes the synchronous wait.
- IsSorting was a non-atomic check/set without finally. Exceptions could leave it true. Unrelated successful slot responses also closed the pending move as failure rather than continuing to await its matching slots.

## Narrow changes

- `Library/FunSro.Core/Objects/CharacterInventory.cs`: Sort atomic lease/finally, stop on lost session/Training/exchange/action/VIP activity, explicit outcome logs; merge calls opt into5000ms wait. Existing public3-argument MoveItem ABI/default500ms preserved. Matching B034 source/destination required; unrelated successful move responses ignored. No new opcode/schema.
- `Library/FunSro.Core/Objects/InventoryStackSort.cs`: pure transaction loop reused by Sort. Fresh slot/item/count snapshots, quantity-based expected state verified after each successful ack; no optimistic mutation. At most2×capacity merges, each must eliminate source or fill destination. Stop on rejection/timeout/state mismatch/cancellation; no blind retry or success while mergeable pairs remain.
- `Plugins/FunSro.Inventory/Subscriber/InventoryUpdateSubscriber.cs`: one queued background worker; finally releases queue lease, no packet-thread waiting. Reentrant update while sorting cannot create another active sort.
- `Plugins/FunSro.Inventory/Views/Main.cs`: manual Sort refuses active SmartSort and captures original inventory rather than resolving a later session in worker.
- Existing packet receive handler remains responsible for actual inventory mutations; Proxy processes handler before callback. Protocol unchanged.

## Validation

15/15 focused tests PASS: >10 merges (31), empty slots/empty inventory/distinct unordered items, identical partial stacks with quantity conservation, consecutive moves, rejection/timeout/no retry, ack without matching state, external mutation, cancellation, successful next invocation, actual AwaitCallback delayed650ms/timeout/rejection, real Sort busy cleanup on unavailable session, repeated safe rejection, original plugin ABI. Tests: `tools/phase8/InstanceProbe/InventorySortProbe.cs`; log `artifacts/inventory-sort-tests.log`.

The snapshot/transport tests are synthetic. Callback timing tests invoke the real callback class without network. Busy cleanup is exercised on unavailable-session exits; no claim of live race stress or injected production exception. No server Sort acceptance yet.

Build: isolated MSBuild Release x86, final incremental0errors/0warnings (initial full build221 inherited warnings). Test output:
`dist/FunSRO-2.11.1-InventorySort-Test/FunSRO Bot.exe`.
No outer Release ZIP generated. CorrespondingSource.zip required by existing AGPL packaging retained/synchronized; manifest regenerated. Current working release and its ZIP unchanged. No game process/UI/login/Training/live Sort launched.

Combat, Skills/Buffs, Loot, Protection, settings serialization, CombatEvidence, connection and translation source were not modified by this fix. Sort now refuses running Training to avoid overlapping bot actions. An unrelated in-flight inventory operation cannot be globally correlated because B034 rejection has no per-request identity; unexpected state causes a safe stop, not retry. This is not a new global inventory scheduler. SmartSort algorithm remains separate and was not live-tested.

## Required live acceptance (not authorized to execute automatically)

User should choose a safe stopped-Training session, retain inventory screenshot/counts, run this test build only after deliberately closing the relevant app (no replacement of a running process), and approve one Sort. Observe >10 merges if such inventory is available, server acknowledgements/state, final remaining stack pairs and explicit outcome. Verify item totals and connection retained. Do not retry automatically on rejection/timeout; retain minimized slot-operation evidence. A login/restart is not authorized by this report.

No reference FunSro/old FunSRO/client/server/SQL changes, no reset/clean/push, no version bump. Prior DPI150%/display restore and live release acceptance remain separate unfinished work; this task did not change Windows display settings.
