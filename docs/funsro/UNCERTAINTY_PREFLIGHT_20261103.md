# HUD uncertainty preflight — 2026-11-03

- Source: `Botbases/FunSro.Training/Bundle/Loop/AutoRoutePathfinder.cs`, `TryBuildObservedPrefix`, `CheckObservedEnvelope`, optional existing A* segment constraint.
- Root cause: original centre-smoothed corridor intersects `bagh_Fgarden01_01` for one allowed start corner; whole start area itself is clear.
- Proof:15/15 focused real Data.pk2 assertions; existing fine-grid A* finds4-point16.25m alternative while retaining full1.5m uncertainty + configured0.5m clearance on each corridor. Heights geometric, position ClientObserved.
- Release Training/app/probe build passed in existing isolated staging. Local test mode `tools/phase8/InstanceProbe/NavigationLinkProbe.cs`: `navigation-link <client> <scratch-user> <staged-build> <evidence-output> uncertainty-validate`.
- Live: one isolated login, new actual location visually(-9066,-811). Existing OCR rejected fresh samples; safe STOP before any move.0 new segments/0 new movement. No consecutive-live acceptance or Kark arrival claim.
- Ready, Compatibility/Training/movement off;74 inventory entries and gold unchanged during this attempt. Previous user profile change predates launch and was preserved. Daily/shortcut/rollback unchanged; no new dist Candidate.
- Next required evidence: a valid fresh automatic HUD observation at the actual location. Do not treat the obsolete fixture or engine estimate as current confirmed position; do not weaken OCR uncertainty to force a route.
