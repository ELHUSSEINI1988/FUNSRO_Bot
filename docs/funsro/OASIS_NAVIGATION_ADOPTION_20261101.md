# Oasis navigation reuse and Baghdad collision

2026-11-01. Same beta.3, engine2.11.1. No active binaries/profile replaced.

## Actual reuse

NavLinkGraph now adapts Oasis NavigationManager.GetSemanticName, semantic grouping from CalculatePathToTrainingArea, nearest single start/end anchor under1000m from GetNearestNodeId and bidirectional walk adjacency. Existing FunSro script execution is retained; no additional movement engine created. WorldNavigationPlanner prefers this data path when covered, then falls back to the existing native planner. Native teleport validation, fees, cancellation and Stop remain separate; Oasis blind retries/remote auto-download were not imported.

Two adapter defects were reproduced and corrected: overlapping sets of8 start/goal anchors could return without traversing a NavLink edge; matching Oasis's single nearest-anchor selection removes that shortcut. Raw node coordinates also reset a resolved nonzero native height back to zero, producing an invalid zero-distance ray during final validation. Endpoints are now resolved once and continuation uses the last resolved waypoint. Semantic aliases at the same floored world metre/region are merged as in Oasis, with each resulting physical connector still validated.

AGPL/license/authorship retained; local source SHA and precise scope in Dependencies/Navigation/OasisBot-PROVENANCE.md. This is selective reuse, not a claim that the complete Oasis application was ported. Current data still has no Baghdad22362/22106 nodes. No arbitrary interpolation through that gap is permitted.

## Tests and collision evidence

- Oasis7/7 PASS: semantic aliases, negative floor coordinates, disconnected graph cannot bypass edges, alias-linked route, reverse walking edge, missing Baghdad coverage blocked, and a real pinned-data covered walk5027.25,1686.75 ->4998,1686.9999 checked against owned-client NavMesh. The graph fixtures are synthetic except the last pinned-data case. All execution Offline.
- Global29/29 PASS including positive complete Hotan->Phantom planning; Jangan->Grassland falls back to native geometry in this fixture. Do not label it an Oasis runtime pass.
- Walking38/38 and recovery8/8 PASS; full MSBuild Release x86 PASS with inherited warnings. Initial compile failure and failed adapter regression are retained; final logs show the corrections.
- Compared123 surface selections around the failed segment at three input heights: zero differences from a fresh nearest-surface calculation. Therefore no speculative surface-selection correction applied.
- Building-segment diagnostics: original planned rays remain clear in this implementation. Actual stopped point(-8543.7,-936.6) resolves inside INS3076 bagh_Fgarden01_01, TC0; ray to(-8540,-930) is blocked by its GE0 (Blocked,Global). The planned segment and actual point differ. This does not establish whether clearance, server correction, interpolation, object indexing or another traversal issue caused the discrepancy. No guessed clearance radius or collision bypass added. Native server/client NVM hash equality from prior investigation retained.

Evidence artifacts/OasisCollision: Before/surface-selection.json (123 samples), Segments/building-segments.json, oasis-tests-final.log, global-tests.log, walk.log, recovery.log and build logs. The diagnostic probe only reads owned data; it sends no packets.

## Live boundary and remaining work

No new login, movement, Return, Reverse, skills, pet requests, purchases or Training start in this task. Existing owned25740/client25960 remain the prior NavigationLinkFix candidate on the private TheOnly fixture; last established state Ready/TrainingOFF in Baghdad. Original settings remain untouched by these source/build changes. The new Oasis adapter is NOT hot-deployed.

The user's requested continued live journey is blocked by the unresolved local collision, not by missing NavMesh loading. Existing NavMesh is loaded and was used in every diagnostic. Replaying the old full plan would repeat a known unsafe/failed route, so no live attempt was made without a demonstrated fix. Need a verified local passage from the actual stopped position or a reproduced object/correction defect before resuming. Full Phantom arrival, automatic Training resume, new live in-flight Stop and a second live destination remain unverified. Product stays BETA; no Stable or full Oasis live-navigation claim.
