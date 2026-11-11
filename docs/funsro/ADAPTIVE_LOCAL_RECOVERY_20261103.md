# Adaptive local recovery — 2026-11-03

## Fixed existing defect

LoopBundle's prior failure branch checked a fresh WaypointPositions sample, then scheduled retry; RunAutoRoute subsequently planned from Game.Player.Movement.Source instead of that checked sample. This could relabel an interpolated origin as confirmed. Corrected the existing handoff: retain sample+Player identity, revalidate freshness/session/stopped state at consumption, and use sample.Position. Strict sender similarly prefers this valid confirmed stopped source for its native ray check. No new planner/engine/OCR/navigation extraction.

## Conditions / bounds

WaypointPositions.Sample now retains source provenance. Recovery accepts only B023StopPosition, <=3seconds, finite coordinates, same current player/proxy, no newer destination update, and bot running/Ready/stopped. B021 movement-start source is NOT a stopped-position guarantee. Movement failure reasons retained in existing ScriptManager.LastMovementFailure. Timeout with absent/old data ->PositionEvidenceUnavailable; fresh source without observed goal progress ->NoObservedServerProgress, NOT automatically an obstacle.

Only eligible failure + fresh stopped source + real native Move Raycast collision with nonnullhit may schedule local recovery. Failed directed source->target fingerprint is remembered for this route; same failure cannot schedule recovery twice. Native Raycast already excludes that STATIC blocked segment in existing A*; no region blacklisting or new dynamic-obstacle grid. Default1 recovery, configurable FunSro.Training.LocalRecoveryAttempts clamped0..2. Stop/session/source expiry cancels eligibility; route reset clears memory. No same-target verification request remains in strict walking: the failed experimental duplicate MoveTo branch was removed. Normal missing-arrival telemetry is still safely blocked, not fixed by guessing.

Recovery uses existing AutomaticRouteStore/AutoRoutePathfinder.TryBuildLocal with height/raycast/tile validation. No valid LOCAL alternative ->stop, without global/NPC/Reverse fallback. WorldNavigationExecutor's broader world-route failure remains stop-only; this is a constrained local correction, NOT universal adaptive travel or dynamic-obstacle recovery without trustworthy position.

## Offline evidence

14/14 new source/recovery gate tests;6/6 native integration cases against real Data.pk2 and final packaged binaries: Bagh_City_Rgate01 collision from historical actual-stop fixture; existing A* alternative; each segment Validate; direct blocked segment not reused; unusable target height refused; existing planner cancellation before route publication. Fixture's trusted stopped sample is SYNTHETIC, not a new live B023 observation. Blocked object is geometry evidence only, NOT proof it caused the old physical stop. Fully enclosed valid native component was NOT tested; invalid-height negative case does not claim that coverage.

An initial native negative fixture incorrectly assumed every blocked terrain tile is unusable despite object/surface resolution; discarded that assertion instead of changing geometry. Intermediate probe compile-name collisions corrected. One stale probe binary accidentally executed legacy link checks after failed compile; these are NOT counted as adaptive acceptance. Successful final builds guard exit codes. No old B02160/14 suite or long live test intentionally repeated; packaged gate/native checks repeated only for actual candidate binary verification.

Product build0errors (incremental0warnings); isolated release build0errors/222inheritedwarnings. Final affected Core/Training builds successful. Candidate ONE folder dist/FunSRO-Bot-v0.1.0-beta.3-AdaptiveLocalRecovery-RC-20261103, inactive/unlaunched.229manifest entries0mismatches. Core7C9B38C614EC10E6A5BD30E46C7B600D24DFEF7C3C1CB7AD6B22BCA040837E0D;Training144529863C43965D0F0FCEDDFA0E217A655BC0C770A6B8199983599AB800DA0F. Matching changed source files verified inside CorrespondingSource.zip. Status file explicitly experimental/notDaily. Previous candidates/Daily AttackTargetRace/rollback/settings retained, active MovementVerification bot22740/client18956 not modified/restarted.

## Live / remaining limits

No new live command. Last recorded attempt is ArrivalUnobserved with no new source, not fresh authoritative stopped evidence; it is NOT safe to manufacture obstacle/recovery from it. No demonstrated live detour or consecutive waypoint success, no Baghdad->Kark/global test, no Stable acceptance. Fundamental normal-walk progress source limitation remains. Recovery can choose an alternative with trusted data; it does not create that data.

Runtime files: WaypointProgress.cs, ScriptManager.cs, MoveScriptCommand.cs, LoopBundle.cs. Focused existing probes: WalkProbe.cs/Program.cs/NavigationLinkProbe.cs. Source caches/graph/AutoRoutePathfinder algorithm and user options unchanged. No character file writes by new runtime because candidate never launched.

## Closed visual feasibility carry-forward

Previous task found real native coordinate HUD X:-8681 Y:-750, separate from bot Sidebar X:-8680. Existing old PositionHudCaptureService already crops1280x960 HUD but has no trusted numeric reader. One real native screenshot used for bounded offline Windows OCR test (no new capture subsystem). Exact reads3/5 synthetic scale/ROI cases;125% resampled-image case and one-pixel crop shift lost X. These were NOT physical Windows DPI tests. No reliable automated coordinate provider accepted/integrated; OCR not a navigation dependency. Old project untouched. Evidence artifacts/ClientHudFeasibility/offline-cases.json and native-client.jpg; no further OCR work in adaptive task.

Logs artifacts/MovementVerification/adaptive-{build,probe-build,tests,native-tests,packaged-tests,packaged-native-tests,final-core-build,final-training-build,package,hashes}.*; native geometry artifacts/AdaptiveRecovery/PackagedNative/adaptive-native.json.