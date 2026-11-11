# Source-first navigation and focused repairs — 2026-11-01

Status: v0.1.0-beta.3 BETA; not globally accepted.

## Sources actually compared
- Local OasisBot-main NavigationManager: semantic region/metre keys, nearest single anchor below 1000 m, bidirectional walking graph, directed teleport links, GenerateRBS interpolation. SHA256 39CA5C40B6B2985191B448395D847C295EFD0832FAB356CC0A18F81D491B6CB7. Existing FunSRO NavLink adapter adopts these rules; FunSro movement/script execution retained. Oasis does not provide an obstacle-aware local planner in that generator. Baghdad regions 22362/22106 have no covered NavLink anchors; data cannot establish the missing passage.
- Pinned NavLink v0.2.1: existing provenance/license retained in Dependencies/Navigation. No fabricated link.
- Local RSBot_EGYPW commit ac72ea4dbe03f05a92c51087f7447301f9c97d6f is EGYPW/RSBot-EGYPW, not the requested myildirim fork. No equivalence claimed.
- OpenSilkroadMap implementation was not obtained/reviewed (earlier network failures). No code adopted or compatibility claimed. No further internet search under the repair-only instruction.

## Proven Baghdad defect and narrow repair
The recorded ray (-8460,-1000) -> (-8390,-1020) crossed region 22106 -> 22107 and incorrectly returned Reached, while the same line starting just inside the destination region hit native instance INS33797 Bagh_terrace_pillar01 / GE4. Terrain attached InternalEdges but omitted GlobalEdges from source cells. The local Oasis implementation shares that omission. Global edges now attach to their source cells; destination linking is lazy, using the existing Link method, avoiding eager recursive world loading. A no-exit ray into another cell is blocked. Border geometry is 2D: preserve height across intersection and resolve the destination surface with the existing NavMesh API. Existing AutoRoutePathfinder height-preservation fix retained. No third pathfinder or collision bypass.

Final native regression: 12/12. Existing planner finds a native-validated three-point detour from the recorded pre-step position: (-8410,-1000), (-8390,-1010), (-8390,-1020). From the trapped actual position (-8414.5,-1013), no verified exit is found: safe failure retained. These are calculated Offline results, not a recorded live walk. The old full Hotan-to-Phantom positive test now FAILS under truthful border collision checks. Its prior PASS cannot be carried forward. No repeated long trip, fee, Return or Reverse expenditure in this final validation. Full navigation remains unaccepted.

## UI and Recovery
Training Main.cs restores former panel heights/positions. Use Reverse and Automatic route remain independent. Existing NPC teleport/fee controls moved to the Automatic route right-click menu with unchanged setting keys. Actual repaired application screenshot confirms normal main layout and the context menu.
LoginRecovery.DisplayStatus reports Ready without an attempt counter. Existing Recovery diagnostics button is debug-only; a manually opened debug dialog also omits attempt count while Ready. Recovery ownership, close/restart logic, retry scheduler and Automated Login are unchanged. One normal login on the repaired Candidate reached Ready; no nuisance dialog. No new disconnect test was needed or performed.

## Pet evidence — distinguish working sequence from unresolved historical stall
Protection DLL is byte-identical to SourceFirst and proven PetNavigationContinuous: SHA256 4E2E6D5239B9D3AD6E29FA8214BF7FF020BBD8EEFD96F26F30ED70EBE74C0407. No Pet source modification in this repair. The actual SourceFirst user profile had AutoSummon/AutoRevive enabled and its log already proves automatic success at 18:26, then later PendingRequest / native character-action guards. Disabled flags in our private navigation fixture do NOT explain the user's historical stall. Exact cause of the historical pending action is not established; unknown requests were not cleared or retried blindly.

LIVE repaired Candidate / TheOnly, private isolated profile:
- 21:36:51 Start; naturally Dead Night Fang, slot48/item41181/model41225/level116. Soul Tail skipped for missing compatible revival item.
- One automatic revive request 704C, B04C acknowledged, 3040 Dead -> Active revision1.
- 21:36:52 one automatic summon 704C, B04C acknowledged; 21:36:53 3040 Summoned revision2; actualSpawn=true, UID131116. No manual Revive/Summon and no duplicate request.
- One Lv6 resurrection stone: 419 -> 418. Normal pet HP protection also consumed Water of Life (first stack 14 -> 10 observed after Stop); not a zero-consumption test. Fellow sidebar and HP confirmed visually. No deliberate death / second death trial.
- 21:37:05 Stop, Ready; character location unchanged at Arabia Coast (-8350.6,-2567.4). No attack, movement, Return or Reverse. Reverse stacks 500+37 unchanged. Normal pet healing can continue while Training is stopped; Stop here proves Training stopped, not all protection handlers disabled.
- Original SourceFirst User five settings files SHA unchanged. Private test configuration intentionally disables travel/attack; it is not the user's gameplay profile. Active original binaries were not overwritten; old owned session closed normally only to load the necessary fixes. Candidate left Ready/Training stopped. ExpBase not opened in this task.

## Verification and delivery
MSBuild Release x86 full solution PASS after fixing an initial ambiguous ContextMenuStrip compile error. Recovery9/9, profile isolation8/8 plus layout assertions, Pet autonomous62/62 (synthetic), Walking38, route Recovery8 and collision12/12 PASS. Legacy full Hotan-to-Phantom planning regression FAIL: not waived. No fresh live recovery/navigation stability acceptance.
Changed repair production files: Botbases/FunSro.Training/Views/Main.cs; Plugins/FunSro.General/Components/LoginRecovery.cs; Plugins/FunSro.General/Views/Main.Recovery.cs; Library/FunSro.NavMeshApi/Edges/NavMeshEdgeGlobal.cs; Library/FunSro.NavMeshApi/Terrain/NavMeshTerrain.cs. Previous AutoRoutePathfinder correction retained. Existing probe files extended only for affected regressions. No project/solution/Designer edits.

One final package: dist/FunSRO-Bot-v0.1.0-beta.3-Repairs-20261101. Previous SourceFirst and earlier releases retained for rollback; never replace active runtime files. Empty public User, corresponding source and legal notices included. Evidence: artifacts/RepairsOnly (test logs, short-replan.json under FinalCollision, live-pet-evidence.log, live-training-final.png, live-fellow-confirmed.png, settings-preservation-final.json, package-audit.json).
