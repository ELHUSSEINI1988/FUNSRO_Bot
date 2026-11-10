# Global autonomous navigation — partial implementation, BETA

Date: 2026-11-01. Product v0.1.0-beta.3 / engine 2.11.1. Existing successful local navigation and pet evidence remain separate. This is NOT acceptance of arbitrary world travel.

## Implemented

- Original adapter for pinned Silkroad-NavLink v0.2.1 AGPL data, with attribution, full license and SHA256 provenance in Dependencies/Navigation/Silkroad-NavLink-v0.2.1. Source: https://github.com/Silkroad-Developer-Community/Silkroad-NavLink. No external executable or remote updater is used.
- Parsed 5251 compatible nodes / 5430 edges; rejected 149 nodes / 181 edges. Of 49 retained teleport edges, 33 match native v234 NPC code, destination ID, region and bounded endpoint positions. Matching is compatibility evidence, not proof that the server permits the transition.
- Native reciprocal-region graph retained; bounded alternative portal search and finer collision-checked local connectors added. All walking stages must be validated before execution. External graph coordinates are hints, never raw movement commands. Missing endpoint connectors fail closed.
- Fixed a reproduced NullReferenceException at NavMeshManager.Raycast when a resolved source mesh/cell is unavailable. Unknown geometry now returns blocked instead of dereferencing null or permitting traversal.
- Typed world plan separates walking from native NPC teleport links. Teleports require explicit opt-in, native link identity and a cumulative fee ceiling; default is disabled, budget zero. Native known packet construction is retained. No guessed opcode or Reverse substitution.
- Execution checks the current connection, character/profile, cancellation and actual stage position. Unknown teleport outcome remains fenced until native completion or a new connection; Stop does not authorize duplicate submission.
- Nearby gate scoring now considers geometric approach cost separately from the real fee budget. Fee-only scoring previously selected a distant free ferry during Offline planning. The corrected test selects the nearby native gate and exposes the actual arrival connector failure.

Changed navigation files: AutoRoutePathfinder.cs, NativeRegionGraph.cs, NavLinkGraph.cs, WorldNavigationPlanner.cs, WorldNavigationExecutor.cs, LoopBundle.cs, NavMeshManager.cs, Training Views/Main.cs and EN/AR Training resources. No .sln/.csproj/.Designer.cs changes for this task. Existing unrelated working-tree changes preserved.

## Actual Offline results

Fresh MSBuild Release x86 full solution PASS; inherited warnings are retained in full-build-final.log.

GlobalNavigationProbe: 28/28 safety/status assertions PASS. This count includes explicit safe-block reporting and does not mean all three journeys succeeded:

| Journey | Result | Planning time |
| --- | --- | --- |
| Native Jangan start to Grassland | Complete validated walking plan | 298 ms |
| Hotan to Phantom Desert | BLOCKED at arrival connector after GATE_AR | 38732 ms |
| Known Phantom local source to training target | Complete validated walking plan | 51 ms |

First blocked native connector: region 22362 -> 22106, source (-8521,-768.5), candidate (-8628,-959.5). Native gate arrival region22618 (-8532.5,-735.7) to goal region19025 (-10362.5,-3448.5) has no complete validated walk. NavLink finds zero source/goal anchors within 200m. The upstream dataset explicitly omits Alexandria/Baghdad in its coverage statement; no unsupported waypoint was invented. This establishes a current planner/data gap, not a proof that the actual game world is impassable.

Regression: Walking38/38; RouteRecovery8/8; Reverse34/34; Pet62/62 plus diagnosis36/36; StartupSelection16/16. All synthetic/Offline. No repeated live recovery/navigation/pet tests.

Evidence: artifacts/GlobalAutonomousNavigation/global-tests-final.log, Results/global-plan-results.json, full-build-final.log, *-final.log, package-audit.json, settings-audit.json. Earlier NullReference reproduction and intermediate failed plans are retained in alex-*.log.

## Live state and limitations

User exposed TheOnly window; read-only UI confirmed TheOnly Lv122 and STOP BOT (Training already running). Owned app18996/client6040 remain on the previous PetNavigationContinuous candidate. No Stop, new movement, login, teleport, pet command, purchase or file replacement was performed in this task. Original 16 configuration hashes unchanged. Current active profile was not rewritten.

No new world journey was started because the required whole-route preflight failed. Prior ExpBase short crossing/Stop evidence is retained in GLOBAL_NAVIGATION_LIVE_20261101.md; it does not validate this new planner, NPC executor or external graph traversal.

Still unverified: positive end-to-end NavLink fallback traversal, live NPC teleport execution/restrictions/fees, new controls visually in EN/AR and actual DPI, arbitrary multi-region global coverage, endurance and AC18. Do not install the candidate as a globally validated stable product. Next engineering work is to resolve/reproduce the named native cell connector and obtain compatible coverage; then validate a full plan before one bounded live journey.

## Candidate / rollback

Independent output: dist/FunSRO-Bot-v0.1.0-beta.3-GlobalAutonomous-20261101.
245 manifest entries, zero SHA256 mismatches, empty public User. CorrespondingSource.zip contains 1200 source/data/license files including the new navigation files and pinned dataset. No credentials or runtime user tree copied by packaging. Previous GlobalNavigation-Candidate-20261101 retained; no active deployment or settings migration. Online update remains disabled.

Executable SHA256: 6F19BFF5BB9A1737EB42640FEDCFF042FF42214A57199ADB99AC1D4EBCDB2256.
Training DLL SHA256: 11462BB84EA3DA9BE10EEFB5F147DF7B020171D836520891FA0D88B48E7402E2.

Rollback is the preserved previous application directory with the unchanged original settings, used only after closing the owned session normally. No automatic rollback/restart was executed. Acceptance status: BETA — GLOBAL JOURNEY BLOCKED BY UNVALIDATED NATIVE CONNECTOR / DATA COVERAGE GAP.
