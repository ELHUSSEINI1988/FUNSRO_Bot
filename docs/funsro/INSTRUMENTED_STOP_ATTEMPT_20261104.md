# Instrumented stop attempt — 2026-11-04

- Isolated app opt-in entry reuses existing movement trace/state; original product/Daily not modified. Release build passed. No movement engine/packet hooks/reader added.
- Read-only bounded journal250 samples/27.609s: Source22617(-8748.359,-720.23834,-431.04367) unchanged; Moving/HasDestination false, remaining0; zero accepted destinations or server corrections.
- Native click interactions opened Portal(W) conversation instead of an accepted movement. Dialogs closed without teleport. This did not reproduce movement stop and does not resolve prior incident. Outgoing request packets were not captured; no claim of proving zero requests.
- First ARM-only window and one controlled isolated reload preserved separately; no false claim a single login or successful single movement. No accepted live movement or collision, no eligibility for AdaptiveLocalRecovery, no forced clear/retry.
- Existing trace EngineCommandStart_NotServerFix at ARM uses current-position placeholder; only serverDestination would identify a real accepted target, and it stayed null.
- Final TheOnly Connected–Ready, Training off, journal complete/STOP latched. Original6 settings hashes unchanged, inventory list/gold unchanged in isolated session, Daily SHA256 and Rollback preserved. No Candidate/release promotion.
- Evidence artifacts/InstrumentedStopMoveLive/{analysis,samples,ready,armed,after,preservation}.json/jsonl,trace-events.txt and native/bot screenshots. Temporary staging code opt-in only, not a shipped feature.
