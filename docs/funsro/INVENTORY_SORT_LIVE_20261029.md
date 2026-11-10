# Sort — approved live trial and update policy — 2026-10-29

Version2.11.1 InventorySort-Test. User explicitly approved one separate ExpBase login and one Sort, TheOnly excluded. No other live action authorized by update-policy preference.

## Actual execution

- Existing separate ExpBase instance lease was available. AutoSort false, automatic Training false, persistent log enabled; existing credential store used without displaying/copying account secrets or modifying reference settings.
- Test EXE PID22072 / spawned client19992. One launch with --single-login, --character ExpBase, separate existing user-dir. No UAC or retry requested. Rigid/ExpBase level50/Ready verified visually; START BOT remained unpressed. TheOnly process20520/client19876 untouched.
- Before inventory33 native list rows saved, quantities captured, original-client inventory was already visible. Display names0 are unknown names, not item IDs. No blanket claim of unique-item identity from display names.
- Exactly one native btnSort invocation at21:37:36 Kuwait. Run2a4e6f25bf084245b0c03988dae5dd0f.
- Actual logs: Started slots33; Result statusCompleted operations0 slots33; Completed:no mergeable stacks remain; LeaseReleased. No Request/Response operation emitted. Therefore this is **LIVE NO-OP**, not proof of successful server-side merge.
- Native UI after remained ExpBase/Ready/START BOT. Before/after rendered inventory rows and quantities unchanged. Busy lease released. No sell/drop/storage/pet transfer/Training/combat initiated, no further Sort. Session left open.

Repeated scroll display names do not establish merge eligibility. The model found no partial-stack pair satisfying Record.IsStackable, MaxStack and ItemId conditions. We did not infer a new bug from a no-op, alter item data, or manufacture stacks. Actual source31-merge success remains Offline only. No packet-send or server-ack proof exists for this live no-op.

Evidence: artifacts/InventorySortValidation/live-result.json, live-sort-events.txt, before/after-inventory-ax.txt and inventory-before/after.png. Credential data is excluded from saved evidence. Confirmation logs are bounded to slots/amount/status/run/tick.

## Updates preference adopted

Repairs are updates of this fork, retaining profiles, plugins, AGPL attribution and rollback. Policy now recorded in UPDATE_POLICY.md. Current repair remains a2.11.1 validation candidate. No new project, automatic version bump, extra release ZIP, running-file replacement or online updater enablement.

Current candidate already passed15 affected tests and isolated0-error build and222-file audit in prior stage. No new source changes/test reruns needed for this no-op. Future release/update package requires successful meaningful live merge validation and other essential acceptance checks. Network feed/signing-key/consumer-launcher deployment remains pending; local update foundation is not an online update service.

## Remaining work and stop condition

Cannot promote to STABLE ACCEPTED from this trial. Need a later separately authorized single Sort with naturally available model-eligible partial stacks; do not split/create items to force it without separate authorization. No auto retry under the consumed approval. A full unique ItemId/slot baseline, quantity conservation and actual matching ack/state proof must be collected when that meaningful trial is prepared.

DPI125% actual capture previously exposed Training overlap; saved fix candidate tested at120DPI.150% actual screenshots/restore100% and final combat acceptance remain unfinished. No unrelated live UI/settings actions were taken now. Online updates still disabled; no production SQL/server/client/reference/old-project edits or push/reset. Clientless counters24/24,14/14,46/46 unchanged.
