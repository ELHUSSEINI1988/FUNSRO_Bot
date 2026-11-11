# Navigation link 22362 -> 22106 — investigation and validation

2026-11-01, FunSRO Bot v0.1.0-beta.3 / FunSro engine compatibility 2.11.1.

## Proven cause and narrow fix

The disputed connection exists in native client data. Both outdoor NVMs are present and have reciprocal borders. Region22362 is nv_575A.nvm, region22106 is nv_565A.nvm. Their grid coordinates are (90,87) and (90,86); the shared world Y boundary is -960. Native local coordinates use 1920 units per region; world coordinates use 192 meters. Before/after crossing samples use worldY -959.5 / -960.5. No synthetic link, client edit or coordinate offset workaround was added.

The Release-only defect is in Library/FunSro.NavMeshApi/Terrain/NavMeshTerrain.cs, ResolveCellAndHeight(ref Vector3). It called TryFindHeight(ref vPos) only as a Debug.Assert argument. The compiler removes the conditional assertion call AND argument evaluation in Release. Thus height remained the input (often zero), affecting terrain/object surface selection and local Raycasts.

Owned-client reproduction: source world(-8521,-768.5), region22362, local(1190,1915), resolved terrain QC26. Before correction resolvedHeight=0 while explicit TryFindHeight returned -236.58542. After correction both equal -236.58542. The fix executes TryFindHeight unconditionally and returns null if height resolution fails. No collision/door/event guard was disabled. Read-only Oasis source has the same Debug.Assert pattern at its NavMeshTerrain.cs line202; it was not modified.

## Connection evidence

158 native reciprocal portal candidates were examined across both regions and all their neighbours. For 22362->22106 there are18 reciprocal candidates:16 crossing rays pass,2 correctly remain blocked by native objects. Both endpoints resolve for these candidates. Blocked examples:

- world(-8551,-959.5) departure: Bagh_City_Dunout_S_door, TC0/GE0, instance44034.
- world(-8502,-959.5) departure: bagh_mingal03_door01, QC81/GE10, instance45058.

These barriers were retained. A straight line from the prior entry to the southern portals is not generally clear; local pathfinding must route around objects using correct heights. Absence of a direct ray is not evidence of a missing regional connection.

Full candidate-level coordinates, cells, heights, ray results, hit objects, reasons and provenance: artifacts/NavigationLink22362/FinalEvidence/border-evidence.json. All raw boundary edges, including flags/cell IDs and directional classification, are in native-edges-22362.json and native-edges-22106.json. The18 disputed raw edges have Global flags, not one-way flags. No additional teleport is required to cross THIS border. Other global teleport stages remain independently typed and opt-in; unknown one-way links are not silently promoted to bidirectional walking.

Native NVM SHA256:
- nv_575A: C232E3E78F6B7B95A50EEF7F4FBB475D614DEE87F1A752B64F91F70D9235F04B
- nv_565A: AF4BC7932E5F4C8C96791DCDD26039370BF88F1CBB45ABA2382940EB24F5123A

Oasis/NavLink0.2.1 has zero nodes in these two regions. It cannot repair this gap by conversion. Its pinned AGPL data/provenance remains available, but the successful corrected route uses native client geometry. Source/data license and authorship are preserved. No external binary was run.

## Complete Offline route

Release height6/6 regression checks PASS (nonzero-height fixture, terrain/transform equality, arbitrary input height replacement and coordinate boundaries). Full global29/29 safety/plan checks PASS, including a positive assertion that the complete Hotan-to-Phantom plan succeeds. Walking38/38, recovery8/8 and Reverse34/34 PASS. Full MSBuild Release x86 PASS; existing warnings remain in logs.

Actual TheOnly target verified from UI and private configuration: region19025, world(-10362.5,-3448.5), radius100. Arrival in Hotan was observed at(113.2,14.8); full Offline preflight from that location passed in4310ms approximately (exact log4309ms). Runtime preflight always recomputes from the actual native movement position before submission.

The first policy selected cheaper Hotan5 -> AlexandriaSouth175 -> Baghdad248 (fees30000+10000). Live validation reached Alexandria but the next NPC was unavailable/unselected; no second teleport was submitted. The old combined diagnostic cannot distinguish missing spawn from a rejected selection, so neither is asserted as proven. The Map UI afterwards showed no matching gate among current nearby NPCs; this is supporting evidence only. Stop passed, session remained Ready.

Planner policy was narrowed to prefer fewer native transitions within the explicitly enabled fee ceiling, then compare approach distance/fee score. This avoids introducing an intermediate NPC solely to save fees. It is generic and contains no TheOnly/Phantom-specific production link. Executor diagnostics now distinguish missing spawn from selection failure and report UID/distance only for the latter. No retries were added.

Final preflight chooses Hotan5/STORE_KT_GATE -> Baghdad248/GATE_AR, native fee50000, then65 validated walking waypoints (~3812m). Direct plan passed in5794ms. Unique regions26; ordered chain (one deliberate local detour revisits21850):

23687 --NPC--> 22618 --walk--> 22362 -> 22106 -> 21850 -> 21851 -> 21850 -> 21594 -> 21593 -> 21337 -> 21336 -> 21080 -> 21079 -> 20823 -> 20822 -> 20566 -> 20565 -> 20564 -> 20308 -> 20052 -> 20051 -> 19795 -> 19794 -> 19538 -> 19282 -> 19281 -> 19025.

Every local part was checked against native geometry; global adjacency alone is insufficient. Full points/heights and native transition metadata are in DirectPreflight/global-plan-results.json. Separate Jangan->Grassland positive route also passes Offline; this does not claim a second new live destination.

## Live audit

Owned original app18996 stopped through UI and closed normally, client6040 closed through its Disconnect confirmation; no force kill. Original5 .rs hashes captured and preserved. Private profile under LocalAppData/FunSRO Bot/Validation/TheOnly-NavigationHeight-20261101; account store copied opaquely, never logged/distributed. All actions are on TheOnly only.

First diagnostic process23272 authenticated once but --character was omitted, so the existing single-login guard blocked character entry. Closed normally; launcher corrected to include --character TheOnly, no guard/source bypass. Process7356/client12132 entered Ready16:52:13, Training OFF. One ordinary Instant Return500->499 reached Hotan. Start16:55:18; native teleport5->175 submitted16:55:24 and confirmed16:55:30; approach reached16:55:31; next gate preflight blocked; Stop16:56:07. Gold decreased exactly30000. No Reverse/pet/skill/loot action requested.

A second ordinary Return was used to restore Hotan for the direct verified alternative; first stack499->498 expected, final inventory readback pending. Old candidate closed normally. Final separate candidate launched process25740; authorized TheOnly Ready17:02:01. Start17:02:36; complete runtime plan stages3/fee50000 at17:02:42; native5->248 request submitted once. Final journey/Stop/resource accounting will be recorded below from actual evidence; do not treat this in-progress entry as acceptance.

Final observed result: native Hotan->Baghdad transition succeeded. Engine walking lines1-7 reported reached, line8 requested17:03:04, StuckOrMissingEngineProgress at17:03:19 (15032ms); no retry. UI Stop17:04:17 succeeded, TheOnly Ready, Training OFF. Bot map and actual original-client screenshot agree approximately(-8543.7,-936.6), still inside Baghdad near a building/planter. Therefore the earlier engine-reported border crossing is NOT accepted as actual city exit. Phantom arrival, Training resume and second live destination remain UNPROVEN. No reverse/skill/revival request was issued. Gold readback8886991278 vs8887071278 before these two gate trials: exactly80000 spent (30000+50000). Stones421 unchanged in the observed inventory before the final trial; no new revival request. Both ordinary Return consumptions were intentional; final stack498 readback not independently collected, so the count remains expected, not asserted as measured.

Read-only server NVM hashes match the client's two NVMs exactly (server-nvm-hash-comparison.json). A terrain-file mismatch is not supported by that evidence; object assets or ray traversal/surface selection are not ruled out. The current blocker is local collision/engine-versus-actual movement near the building, not absent regional topology. No collision bypass, blind re-send or speculative waypoint workaround was implemented.

## Oasis comparison after user steering

User asked why NavLink was not being used. Re-read the actual Oasis NavigationManager.cs: LoadLinkageData, CalculatePathToTrainingArea, GetNearestNodeId, FindPath, GenerateRBSFile and AddMoveCommands. Oasis consumes the SAME upstream Silkroad-NavLink release URL. It chooses nearest anchors only under1000m, builds walk/teleport graph edges and interpolates move commands at50m. No NavMesh/Raycast call occurs in those path generation methods. The dataset has zero nodes in22362/22106; nearest Baghdad arrival anchor was >2106m away and Phantom target >1003m away in the retained coverage investigation. Thus even Oasis's1000m endpoint rule does not supply this requested journey. Increasing our limit or interpolating across the unsupported gap would not demonstrate a safe road.

Our adapter imports that data (5251 compatible nodes,5430 edges,33 native-compatible teleport matches) but the currently successful Offline Baghdad connector comes from native geometry. Reading/importing data is not a positive end-to-end NavLink traversal test; that remains unproven. Following the user's concern, no further production layers or additional live journey were added after this comparison. Next narrow task: reproduce the building collision in the shared NavMesh/object traversal and compare Oasis behaviour on a genuinely covered route. Do not repeat login/return/gate expenditure until that preflight defect is resolved.

Final original profile audit5/5 SHA unchanged. Current owned process25740/client25960 remains Ready/Training OFF in Baghdad on the private fixture. Previous original profile and candidates retained. Evidence: live-navigation-evidence.log, live-client-blocked.png, original-settings-after.json. Product remains BETA; complete live global acceptance FAILED at local movement, safely stopped.

## Candidate and preservation

Final separate candidate: dist/FunSRO-Bot-v0.1.0-beta.3-NavigationLinkFix-20261101. Prior GlobalAutonomous and initial NavigationHeightFix candidates preserved. Public User empty; no runtime account/config/log tree packaged. Full corresponding source and AGPL notices included. No active EXE/DLL overwritten, no version bump, no server/SQL/client file changes. Online update disabled. Final acceptance remains BETA until live outcome and remaining conditions are documented.
