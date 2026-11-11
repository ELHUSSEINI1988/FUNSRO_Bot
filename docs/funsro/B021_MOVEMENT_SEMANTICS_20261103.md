# B021 movement semantics — 2026-11-03

## Fields supported by current v234 reader

EntityUpdateMovementResponse first consumes UInt32 entity UID; Movement.MotionFromPacket then consumes:
- Byte/boolean HasDestination.
- If true: Position.FromPacketConditional(false): UInt16 Region, then X/Z/Y Int16 for field maps or Int32 for dungeon. No World/Layer IDs in this branch.
- If false: one mode byte discarded by current reader, then Int16 angle. Source comments describe spinning/keywalking but exact original-client mode interpretation was not independently proved here.
- Byte/boolean HasSource.
- If true: UInt16 sourceRegion, sourceX/sourceY as Int16(field) or Int32(dungeon) divided by10, height Float32. Destination and source have DIFFERENT encodings, exactly matching local Oasis reader.

This is the consumed schema in current FunSRO/Oasis code, tested with actual decoder fixtures and consistent with existing live traces. No full raw live payload was retained, so do not claim a complete audit of any unconsumed fields. No Arrival flag, request ID, arrival timestamp or result code is parsed. B021 is ENTITY MOVEMENT UPDATE, not an intrinsic per-request/per-waypoint arrival ACK. Matching UID/destination is evidence of movement update consistent with request, not proof of reaching it. HasSource=false means source block absent; it does NOT mean arrived, no error, or stationary. HasSource=true supplies a source that may initialize/rebase/correct movement depending on context; there is no separate correction flag in this reader.

EntityUpdateMovementResponse optionally calls SetSource then Move(destination/angle). B023 handler applies stopped absolute position;3028 applies absolute source. Existence of these handlers does NOT establish a mandatory final packet per waypoint. The recorded single LIVE run had source+destination at departure, then destination-only on one verification; no new source. This explains ArrivalUnobserved precisely: CheckVerification required a new source sequence, but Last remained departureseq1 while destination became seq3.

## Dead reckoning and current limit

FunSRO SpawnedEntity.Position returns Movement.Source. CheckMovement advances that field by velocity*elapsed and assigns Movement.Destination when remaining local duration expires. OasisBot-main uses the same model, and its MoveTo uses a duration wait; transplanting it would restore the forbidden estimate-only completion. B021/3028/B023 can correct state; they do not make all intermediate interpolated positions authoritative.

Original owned SRO_Client.exe contains ASCII CNavigationDeadreckon at fileoffset13979396. This establishes the symbol/string is present, NOT its field layout, live state, collision behavior or a callable supported interface. Current FunSro.Loader.Library/Library.cpp exposes network-redirection/setup hooks, not a verified navigation-position/arrival export. No client-state observer/IPC is integrated into current strict movement. No new hooks, injection, client memory reads or security bypass introduced.

Therefore the three requested guarantees cannot currently be established solely from received destination-onlyB021 plus the local interpolator. The missing component is a verified actual-client navigation observation (entity/session, actual position, moving/stopped, timestamp and provenance), or a documented existing protocol observation that independently establishes actual progress. A second movement request is not that guarantee, as the existing live run already disproved. Do not infer packet semantics from missing source, wait forever, loosen safety checks, or repeat the live run. Existing source-derived correction can halt stale queue; current NavMesh planner can replan from a trusted source when available. Continuous resumption without such a source remains unproven.

## Focused tests / changes

Only tools/phase8/InstanceProbe/WalkProbe.cs (Protocol method) and Program.cs (movement-protocol dispatch) extended. No runtime source edit or new diagnostic transport/engine/UI. Tests14/14 actual B021/B023 handlers cover separate fields/scaling, source+destination initiation, natural local progression without final packet, no actual-source progression despite predicted endpoint, destination-only response preserving prior source, late changed-source rebasing, correction halting completion, cancellation, and optional fresh stopped-position arrival. They do NOT prove the server emits B023 at every endpoint. Obstacle-specific NavMesh geometry was already proved; not repeated or relabeled as a protocol test.

Probe MSBuild successful. Initial probe used separately built dependency (hash different due build context); reran the14cases after copying actual packaged Core into isolated Probe: hash90A4D89C963C3453E12DF3002115874697113D736049E6FF1846D5F2035CB0CC,14/14. Existing60tests not rerun. Logs artifacts/MovementVerification/{protocol-build.log,protocol-tests.log,protocol-packaged-tests.log}. No product build/Candidate, live command, login, restart, Reverse, item use, settings change or session interference. Existing bot22740/client18956 remain present; no fresh independent Ready/position claim from PID alone.

## Five answers

1. B021 movement-state update with optional destination/angle and optional source; not arrival.
2. ArrivalUnobserved: verification response had destination but no new source; old departure sample cannot prove arrival.
3. Current trustworthy progress sources are optional server absolute source/stopped fixes. Other FunSRO positions remain estimates; no reliable independent continuous client observation exists here.
4. Several consecutive LIVE waypoints have NOT passed the new acceptance criteria. No new live attempt justified in this continuation.
5. Baghdad->Kark NOT ready. Need verified client-progress observation or supported protocol evidence, not more NavMesh/teleport changes or same-target verification attempts. Existing Candidate remains experimentalBeta, DailyRC/rollback preserved.
## Final position integration check — 2026-11-03

Original local FunSro Player.MoveTo:734 and Oasis Player.MoveTo:733 wait a computed duration after B021. Both expose interpolated Movement.Source, not independent client navigation. Original Script MoveTo return advances waypoint; server updates can rebase estimate. Current ReadProcessMemory is launcher/security initialization, NOT position integration. Loader has no validated navigation-state export. Old visual reader supports stats/identity, not coordinates; no old-source changes.

ServerConfirmedPosition exists in packet-derived WaypointPositions; EstimatedPosition exists in entity interpolation; ClientObservedPosition has NO producer. No relabeling accepted. Smallest safe implementation without hook/guessed addresses: reuse existing owned-window capture for native minimap X/Y; add calibrated coordinate recognition/freshness/confidence+uncertainty, validate EXE hash/PID+start/HWND/region (reject ambiguous edge/dungeon), feed distinctly observed samples to existing progress/NavMesh checks. This is a specific missing integration, not implemented/validated functionality. No new movement engine or WPF migration needed. No new runtime code/build/tests/Candidate/live attempt undertaken without trusted input. Full live multi-waypoint success and Kark readiness remain false.