# Walk to Training — candidate validation 2026-10-30

Product: 0.1.0-beta.3 / engine 2.11.1.2. **Not live accepted; no Stable claim.**

## Route evidence and live boundary

Read DEVELOPMENT_CHECKPOINT and preserved all working-tree changes. Searched all .rbs files in this fork, private validation profiles, and the reference E:\SRO\FunSro-full-2.11.0-app read-only. No recorded Town→Grassland route found. The original town25000.rbs contains NPC/service movements inside town, not a gate-to-camp route. Its end is sector168,97 offset987,1335 (world6434.7,1093.5). The only non-town script found in this fork is artifacts/AutomaticLoop/recorded-camp-route.rbs, two NavMesh-generated points beginning from the field at6374.9,636.7; despite its filename, it is NOT a recorded town exit. Do not concatenate these with invented bridging points or present generated points as live recordings.

The private active ExpBase_LoopValidation has an empty FunSro.Walkback.File. Therefore no live Walk run, Return, Reverse, new login, new services cycle or movement command was initiated for this task. Executed live waypoints=0; duration/start/end of a walking trial=N/A. Reverse consumption caused by this task=0; no new authoritative inventory snapshot was requested, so current stack quantity is not independently revalidated. Previous recorded quantity1 belongs to the earlier accepted Reverse cycle.

Read-only UI check after source work: own bot1512/client10276 retained, ExpBase Ready, START BOT displayed, HP5984/5984 and MP1911/1911. Map then showed6362.1,628.0; old configured area6374.9,636.7. This changed position is not evidence of a route run by the agent. Separate bot8284/client28620 received no input or process action. Running app still uses prior AutomaticLoop candidate; updated binaries were NOT deployed over it.

## Root causes addressed

1. Return checkboxes were reparented into FlowLayoutPanel returnOptions, but Main.LoadSettings/ApplySettings enumerated only direct groupBoxWalkback children. Saved Reverse/mount/speed settings could disagree with visible controls, and toggles could fail to persist. They now enumerate the actual nested controls and reload under the settings-write guard on OnLoadCharacter. Explicit Walk to Training / Reverse Return to Training selector uses the existing checkBoxUseReverse config key; internal IDs and schema unchanged. Walk disables that key and does not invoke Reverse fallback. EN/AR labels added.
2. Player.MoveTo(...,sleep:true) estimates travel duration; SpawnedEntity.CheckMovement advances local position and can assign destination when its timer expires. A later local DistanceTo<=5 check is therefore not independent server arrival evidence. Existing general movement implementation remains unchanged. Strict walkback instead submits through existing MoveTo(...,false,cancellation), then waits for fresh packet-derived position plus stopped movement. Existing decoders0xB023/0x3028 and HasSource in0xB021 record only the own Player's latest position with proxy identity. No new opcode/request, client injection or packet payload logging added.
3. Strict walkback preflights every line before movement: finite invariant-culture coordinates, valid sector widths, <=100m gaps/current-start distance, nonempty bounded script, walking-only commands, endpoint inside configured area. Unsupported non-move commands are refused rather than guessed; town service scripts retain their legacy path. All points execute in sequence; nearest-later-waypoint skipping is disabled. Loop completion uses area radius and stopped movement rather than the legacy80m threshold.
4. A blocked walk could previously be cleared by Bootstrap's proximity branch within80m. Suppressed return state is now processed first; a failed walk cannot silently resume combat through that band. Explicit Stop clears its state. Auto-route preparation no longer locally pretends to stop an already-moving character.

## Bounds and limitations

Strict on-foot walk rejects mounted/already-moving state. No blind retries: acknowledgement failure/unknown outcome, redirect, teleport/session replacement, invalid data, Stop, missing progress or deadline halts the route. Missing server progress for15s or waypoint deadline60s causes failure, never arrival. These are failure deadlines only. Last server evidence must be newer than the request baseline and fresh; timer-interpolated coordinates alone cannot pass.

If this server does not emit an applicable source/stop position for a step, strict mode deliberately fails closed; actual message cadence is NOT established by Offline fixtures. Do not relax it to a timer to obtain a PASS. Stop cancels subsequent commands and waiting, but cannot retract a movement already accepted by the server; physical immediate stopping was not tested or claimed. No new stop opcode was invented. Full mounted walking, arbitrary custom walk commands, live stuck recovery and live gate traversal remain unaccepted.

## Files

- Botbases/FunSro.Training/Views/Main.cs: InitializeReturnOptions, LoadSettings, ApplySettings, OnLoadCharacter.
- Botbases/FunSro.Training/Bundle/Loop/LoopBundle.cs: CheckForWalkbackScript, RunAutoRoute, WalkAreaReached, PrepareAutoRouteMovement.
- Botbases/FunSro.Training/Bootstrap.cs: suppressed-route Tick guard.
- Library/FunSro.Core/Components/{WalkRoutePlan.cs,WaypointProgress.cs,ScriptManager.cs}.
- Library/FunSro.Core/Components/Scripting/Commands/MoveScriptCommand.cs.
- Existing EntityUpdatePositionResponse, EntitySourcePositionUpdate, EntityUpdateMovementResponse decoders: record own-position evidence only.
- Build/Data/Languages/FunSro.Training/{en_US.rsl,ar_AR.rsl}.
- tools/phase8/InstanceProbe/{WalkProbe.cs,Program.cs}.

No .Designer.cs/.csproj/.sln changes. Automated Login/Recovery, Inventory Sort, Return/Reverse packet implementations and combat engines not rewritten.

## Verification

MSBuild x86 Core/Training/InstanceProbe PASS. Focused WALK37/37 PASS: route validation, missing/invalid/gapped scripts, no timer arrival, stale/old evidence, stopped/moving distinction, redirect/teleport, deadlines, progress, identity isolation, actual synthetic B023 decoder, actual loader rejects later bad line before first command, concurrent execution lease, cancellation/no false success, complete ordered mock route, original RunScript(bool,bool) ABI and legacy mode, nested setting persistence, two-profile isolation, actual Training blocked-state guard and Stop cleanup. Loop-only Stop9/9 PASS; Recovery tests not repeated.

An initial probe build failed because Player requires objId and the harness has no direct SDUI reference; fixture corrected using Player(0) and runtime reflection without project edits. Initial runtime fixture needed an empty ReferenceManager; corrected. Initial preview had invalid rendering due omitted standard WinForms initialization; fixture now calls EnableVisualStyles/SetCompatibleTextRenderingDefault(false). Inspected final real Offline window correctly displays Walk mode with Reverse destination disabled. Saved artifacts/WalkValidation/walk-mode-offline.jpg. This is an Offline WinForms preview, NOT a live game walk or physical DPI matrix.

## Update / next acceptance

Isolated artifacts/WalkValidation/UpdateCandidate contains changed Core, Training botbase, EN/AR packs, corresponding source and SHA256 manifest; same beta.3 candidate. Previous AutomaticLoop/UpdateCandidate and live candidate preserved for rollback; empty User folder, no private character/account files. Online updates remain disabled. No active-session binary replacement.

Needed next: a recorded, reviewed native Jangan→Grassland walk script reaching the selected training area. Ask for an existing external .rbs path if available. Validate it against the actual current starting position and owned NavMesh before any trial; use a separate test profile with Reverse=false. Only then deploy the inactive candidate as necessary and perform the authorized bounded town exit/waypoints/arrival/resume/Stop test with actual inventory and event evidence. Full Training→return→services→walking→resume remains BLOCKED BY MISSING RECORDED TOWN-TO-FIELD ROUTE.

Original FirstTraining settings retained (previous SHA256 F7B61CFB13491B5826395E256C197B17A981A2BE5C4D1333374350BD54398D1B). Keep later cleanup reminder for additional login/disconnect TEST-only mechanism; do not delete original Automated Login or functional recovery protections.
