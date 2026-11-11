# Universal gate navigation — 2026-11-03

## Gate175→248 LIVE accepted — 2026-11-03 09:07 Asia/Kuwait

User confirmed pasting the one-command script and pressing►once. Read-only follow-up captured exactly one request at09:07:02: runtimeUID10 / refObject26995 / type2 / destinationRef248 / sourceRegion23088. Server world reload followed09:07:06, then destination Type4 refObject41155 / runtimeUID8 / region22618 at09:07:11. The native request handler records outgoing metadata; no standalone B05A acknowledgment was captured. Acceptance comes from actual server world reload and the resulting character state, not merely sending the request or the user's confirmation.

Confirmed own-character SQL state: LatestRegion22618, localX1075/height-236/horizontalY323, matching native destination248. Live bot UI shows **Baghdad, actual world(-8531.7,-737.6), Connected–Ready, TheOnly127, START BOT**. Gold8921340917→8921330917: exactly10000 fee. Same bot27964/client27360, both responding. Training remains STOPPED. No request was sent/repeated by the assistant in this verification; no Reverse, new login, movement or further gate request. Source UID10 and destination UID8 are session evidence, never constants for later sessions.

Private validation settings and original Daily settings remain zero hash changes. Daily RC, shortcuts and rollback untouched. Candidate remains GateApproach-RC-20261103; no new candidate/build/tests were needed for acceptance. General source-position fix is supported by this real gate result; other gates still require their own live UID/selection/arrival checks. Full Alexandria→Kark→Mong→Phantom remains **Offline PASS only**, not a completed live trip or automatic training loop. No universal Stable claim.

Evidence: `artifacts/GateInteraction20261103/Live/gate175-live-evidence.log` and `gate175-live-result.json`. This supersedes the pending-UI-handoff status below. One transition succeeded; do not replay the diagnostic script automatically.

## Actual gate interaction follow-up — 2026-11-03

**New live proof:** after a bounded approach, server Spawn resolved `STORE_SD_GATE1`, refObject26995, **runtimeUID10**, region23088, position **(-16642.8,-275.1)**. Log08:33:47, Ready08:33:52. Gate reference175, object reference26995 and live UID10 are three separate identifiers. UID10 is evidence of this session, never a constant to put in code.

The missing source evidence was in the existing `TeleportBuilding.txt` / `_RefObjCommon`: region23088, columns43..45=(612,910,1089), i.e. localX612 / height910 / horizontalY1089. In contrast, `_RefTeleport.GenPos`=(663,863,526) defines arrival/return near(-16637.7,-331.4), over56m away. After Return, the character was(-16635.5,-329.7), and the gate was not in the received list. Existing Map movement toward the native object reached(-16640.7,-301.2); the Type4 gate then appeared. This demonstrates a range-dependent absence in this observation, not a missing server gate. GenAreaRadius50 is retained metadata, not independently asserted as the server's visibility radius.

User separately confirmed using the gate by clicking it and selecting a destination around06:38; this is human confirmation, not a captured request. Initial current state was real daily combat in Kirk/22359, not the older Ready-in-town checkpoint. Training was stopped08:09:44. One native Instant Return was consumed231→230 for staging; Reverse stayed32+500. No gate teleport has been submitted in this follow-up as of this entry.

**Narrow runtime changes:** RefObjCommon reads a nullable Type4 TeleportObjectPosition; RefTeleport.GetApproachPosition separates approach from arrival, retaining the old arrival if already within25m and otherwise using a bounded25m standoff toward the object. Existing NavMesh still validates every walk; no centre collision bypass. WorldNavigationPlanner uses this source approach without an old NavLink arrival-point override; WorldNavigationExecutor additionally matches actual object ID and logs its resolved UID. SpawnManager and native TeleportRequest log gate metadata only, no raw packets/credentials. No new movement engine, UI, Pet/Recovery/Sort changes. The25m approach worked for visibility at175; arbitrary gates still require NavMesh, live UID, native selection and server acceptance, not universal range assumptions.

**Verification:**16/16 new focused checks cover native source-vs-arrival data, approach, already-near gates, real single Spawn handler, selection decoder,175/26995 rejected as UIDs, UID→248 binding, Despawn/late request/session clear. A direct approach into the static object's centre was rejected and not used. Full corrected route Offline PASS:3 walk legs+175→248+253→254,107188ms, no Reverse. Its height863.3518 is native NavMesh-derived; do not label it an independent live height capture. No full live route claim.

One new candidate after the proven source-position fix: `dist/FunSRO-Bot-v0.1.0-beta.3-GateApproach-RC-20261103`. Build0errors/222inheritedwarnings; release audit PASS;228manifest records/0mismatches; packaged DLLs pass16/16. Core SHA256 `66946850AEE8B4CE91F7B9F5B94FF73D2D0900630FF527340B5ACF2FE7AE3676`; Training `35566F85C30CC08D2F323F5893A1B0A58E0845E44A24753AE3625236CAF91D02`. Prior Daily/GateRegion/TownLoop and shortcuts unchanged. Private and original Daily settings both0hash changes. No active binary replacement.

Controlled deployment closed oldbot12744/client25356 before replacement. An initial launch incorrectly combined --single-login without --character; identity guard blocked entry, followed by initialization timeout. This was a launch-argument error, not a gate rejection; no protection bypass. Corrected --character TheOnly with the same single-login guard produced currentbot27964/client27360 and Ready. No duplicate character session.

**Remaining live step:** existing Script Recorder was opened, recording stopped, for exactly one existing `teleport STORE_SD_GATE1 248` command. Windows automation cannot reliably target its non-listed child editor: typing refocuses the main window and no script text is visible. No Run was issued and no gate test was counted. Human paste+one► was requested; it is not completed evidence. Following that, check actual Baghdad region22618/position,10000fee and Ready, rather than ScriptManager's completion text alone. Do not repeat a rejection/unknown result. Full Kark/Mong/Phantom live travel remains unaccepted until transitions are actually confirmed.

New evidence directory: `artifacts/GateInteraction20261103` (`offline.log`, `packaged-tests.log`, `actual-gate-approach.json`, `centre-approach-rejected.log`, `FullRoute/full-route-geometry.json`, `release-audit.log`, `settings-before.json`, `settings-after.json`). Diagnostic single-command artifact `Live/gate175-once.rbs` is not installed as a permanent walkscript.

The older sections below describe the earlier blocked state and are superseded where this follow-up provides new evidence.

## النتيجة الفعلية

اكتشاف المراجع والمقارنة أُنجزا؛ الملاحة العالمية الحية والدورة الكاملة **غير معتمدتين**. لم تُرسل حركة أو Teleport أو Return/Reverse في هذه المتابعة، ولم تُعد الرحلة الفاشلة.

- قاعدة GameServer الفعلية: **SILKROAD_R_SHARD**؛ الاستعلامات SELECT فقط، Windows Integrated Authentication. لا تعديل SQL/سيرفر/عميل.
- السيرفر: **360 بوابة مرجعية، 322 مفعلة، 363 صف وصلة مفعلة**. العميل: **322 بوابة، 360 وصلة، 39 Optional Teleport**. فرق الوصلات ثلاثة صفوف مكررة للأزواج20→351/352/353؛ لا زوج سيرفر ناقص في العميل.
- عدد البوابات الحية المتاحة عالميًا **غير معلوم**؛ لا يُستنتج من Service=1. الكتالوج يضع RuntimeAvailability=UNVERIFIED وRuntimeUID=null، وليس UID المرجع.

| الانتقال | المصدر والوجهة المثبتان | التكلفة | شرط المستوى |
|---|---|---:|---|
|175→248|Alexandria South،23088،(-16637.7,-331.4)،ارتفاع863 → Baghdad،22618،(-8532.5,-735.7)،ارتفاع-236|10000|116..999|
|253→254|Kirk Field،22101،(-9525,-1122)،ارتفاع0 → Phantom Desert،20815،(-10718.8,-2060.6)،ارتفاع229|0|116..999|

المواضع أعلاه world X/Y وارتفاع؛ SQL GenPos_Y ارتفاع وGenPos_Z المحور الأفقي الثاني. أسماء المناطق مستخرجة من ترجمة العميل، وليست افتراضًا من المعرفات.

## إصلاح مثبت واحد

`Library/FunSro.Core/Client/ReferenceObjects/RefTeleport.cs::Load` كان يحاول قراءة Region السالب الأصلي مباشرة إلى ushort ويتجاهل فشل التحويل، فيصبح0. أُعيد إنتاج العطل مع Core السابقة عند-32768. يوجد **110 مرجعًا مفعّلًا** بهذه الصيغة السالبة. الإصلاح يحفظ نمط16bit بعد قبول المدى[-32768,65535] ويرفض القيم التالفة/المتجاوزة؛ لا تغيير لمحرك الحركة أو Raycast أو البروتوكول.

بعد الإصلاح تتطابق المناطق ومعرفات الكائنات والإحداثيات الأفقية لكل322 بوابة. بقيت أربعة اختلافات بيانات أصلية في الارتفاع للمعرفات364..367: SQL148،Client149. لم تُصحح قسرًا ولم تدخل في مسار القبول. البوابات175/176/248/253/254 متطابقة تمامًا. هذا الإصلاح **لا يفسر غياب175**؛ منطقتها23088 كانت تُقرأ بصورة صحيحة أصلًا.

## Type4 والعائق الحي

`TeleportBuilding.txt` يُحمَّل أصلًا داخل CharacterData؛ الكائنات الخمسة STORE_* هي4/1/1/0. `SpawnManager.Parse` ينشئ SpawnedPortal، وهي مشتقة من SpawnedBionic؛ بحث WorldNavigationExecutor يشملها فعلًا. اختبارات single/group الاصطناعية8/8 تثبت مسار القراءة والبحث، ولا تثبت شكل الحزمة الحقيقية غير الملتقطة أو وجود البوابة الحية.

آخر المحاولة الحية السابقة توقفت عند175 لأن قائمة الكائنات المستقبلة لم تحتو STORE_SD_GATE1 في موضعها المرجعي. لا خطأ تصنيف مثبت ولا UID صالح حاليًا. الربط المرجعي بـTab_RefTactics/Nest/Hive و_RefGameWorldNPC لم يجد سجلات لهذه البوابات، لكنه **لا يثبت أنها معطلة**؛ مسار توليد Type4 في السيرفر لم يُثبت. لا استخدام لمعرف26995 أو175 باعتباره UID.

Oasis يستخدم المسار الموجود نفسه: اختيار الكائن الحي ثم0x705A،UID،نوع2،وجهة؛ لم يوجد بديل مثبت يتجاوز الحاجة إلى الكائن الحي. NavLink v0.2.1 يذكر STORE_SD_GATE1 للوجهات1/5/176، ولا يثبت175→248. الملف المثبت موجود بمصادر المشروع، لكنه غير موجود في Data للحزمة الحالية؛ لذلك لا يُنسب التخطيط الحالي إلى تحميله وقت التشغيل. لم يُدمج قسرًا أو تُعتمد إحداثياته المختلفة لبعض البوابات.

لا بديل حي موثوق من Alexandria إلى بداية Kark مثبت الآن. الربط الهندسي السابق3مقاطع مشي+بوابتين يبقى دليل Offline هندسيًا فقط؛ لا يثبت توافر الانتقالات. لم يُكرر اختباره بلا تغيير متعلق، ولم تبدأ رحلة حية جديدة أو Training. الدليل الناقص المحدد: كائن175 المستقبَل من السيرفر مع UID/العالم/الموقع، أو تفاعل عادي مثبت من العميل الأصلي يحدد آلية الانتقال الفعلية؛ ثم قبول175→248 ووصول حقيقي قبل متابعة253→254. لا تعديل مسار التشغيل بالتخمين حتى يتوفر ذلك.

## الملفات والاختبارات والتسليم

- Runtime: ملف RefTeleport.cs وحده.
- `tools/phase8/InstanceProbe/NavigationLinkProbe.cs`: وضع gate-catalog باستخدام ReferenceManager الأصلي، بصمات المصادر الأربعة، اختبارات16bit10/10 وType4عدد8/8.
- `tools/funsro/Export-NavigationCatalog.ps1`: DiscoverNavigationLinks، فحص Schema، SELECT مرجعي فقط، تصدير ومقارنة؛ أداة تطوير وليست اتصال قاعدة بيانات داخل التطبيق. لا حسابات أو كلمات مرور. الفهرس يضم مصدر البيانات وبصمات العميل للتعرف على تغيّرها، **وليس Cache ملاحة مدمجًا وقت التشغيل**.
- Full Release build: **0 أخطاء/222 تحذيرًا موجودًا**. الاختبارات18/18 نجحت أيضًا مقابل DLL المعبأة. Release audit PASS؛ جميع بصمات manifest متطابقة،0اختلاف. فشل المقارنة السابقة المتوقع محفوظ، ولم يُخفَ كنجاح.
- Candidate واحدة: `dist/FunSRO-Bot-v0.1.0-beta.3-GateRegion-RC-20261103`؛ Core SHA256 `48D8EB90017C6237914720622648C39598ACBBD4159C4BFE240420904BAAD4E6`. EXE: `FunSRO Bot.exe`. لم تُشغّل المرشحة أو تُستبدل ملفات جلسة نشطة.
- Daily RC الحالية AttackTargetRace والاختصارات والمرشحة TownLoop السابقة محفوظة؛ إعدادات User الأصلية0تغييرات بصمات. عمليتا الاختبار12744/25356 بقيتا موجودتين دون تدخل. Ready/TrainingSTOPPED هو آخر تحقق واجهة سابق، وليس ادعاء تحقق واجهة جديد اليوم.
- الرجوع: استخدام Daily RC المحفوظة مع User الأصلي، بعد إغلاق جلسة TheOnly المرشحة لتجنب جلسة مكررة. لا حذف/دمج لإعدادات الشخصيات.
- الترخيص AGPL وإسناد FunSro/RSBot والمصدر المطابق محفوظة. لا تعديل Pet/Recovery/Sort/Training UI ولا Candidate متعددة.

الأدلة: `artifacts/AlexandriaServerLink20261103/{server-gate-catalog.json,client-gate-catalog.json,client-server-comparison.json,remaining-reference-differences.json,before-regression.log,packaged-catalog.log,release-audit.log,settings-verification.json}`. الفهرسان مرجعيان فقط وغير محملين تلقائيًا في المخطط. الإصدار يبقى Beta؛ لم تُنجز مرحلة اكتشاف البوابة الحية أو اعتماد الملاحة العامة/الدورة الكاملة.

## Fresh-session continuation — 2026-11-03 13:03

Previous session closed by user. One isolated TheOnly login reached Ready (bot17800/client20232), but ACTUAL source is Alexandria23088(-16646.3,-256.2), not historical Baghdad. Cloned validation goal corrected to Phantom19025/local55,75,radius20; original files untouched. Active test config: AutomaticRoute true, Reverse false, NPC true, budget0, SkipTownNPCs true. Alternate budget10000 config exists only as an inactive private artifact, never activated. UI helper configuration selection failed outside window bounds and did not commit; no Start/route/gate/Reverse command issued.

New-source Offline check PASS97165ms, 3 walks/2 gates against unchanged GateApproach packaged binaries; sourceZ0 was a test seed, not live evidence. See artifacts/BaghdadMongLive20261103/ActualAlexandria/full-route-geometry.json. Native PK2/NavMesh already loaded; no extraction/new engine/build/Candidate. Live gate175 result above is not repeated. Kark live UID, full suffix travel/training and town loop remain unproven. First blocker is verified runtime test-config activation and actual-source preflight, not a demonstrated new geometry defect. Daily RC/rollback retained; TheOnly left Connected–Ready, Training stopped.
## Native activation solved / actual live suffix failure — 2026-11-03 13:17

Native configuration selector Home/End committed through SelectedIndexChanged/PlayerConfig.SelectConfiguration, verified selected.config + log13:14:28 + real UI. Inactive private validation file corrected legacy BotName FunSro.Default to actual FunSro.Training; fee10000, Reversefalse, AutomaticRoute true, goalPhantom19025/radius20. No runtime code change/new package or original settings edit.

One native Start13:14:52; runtime actual-source full Preflight5stages/fee10000 PASS13:16:27. Existing executor walked3points, submitted175->248 once13:16:29 with current UID10, and confirmed actual Ready22618(-8532.811,-735.77563)13:16:41. Continued toward Kark automatically. Baghdad4points reported reached using native-engine evidence; line5 target(-8690,-820) halted at13:17:01 after15063ms StuckOrMissingEngineProgress. Automatic Stop, no retry/Reverse. Real UI stop(-8642.2,-743.5), connected/START BOT; both processes responding. Runtime progress mismatch, precise collision/root cause not yet proven. No Kark/Mong/Phantom/combat/town-loop success claim. First blocker is this Baghdad local segment, not UI/config. No loosening guards/guessed waypoints. Evidence artifacts/BaghdadMongLive20261103/LiveAttempt. Daily RC/rollback retained; same GateApproach Candidate, still Beta.