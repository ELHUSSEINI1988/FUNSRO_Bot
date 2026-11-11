# Return / Pending — 2026-11-02

## النتيجة
مرشح مستقل: dist/FunSRO-Bot-v0.1.0-beta.3-Daily-ReturnFix-RC-20261102. لا تغيير لرقم المنتج. النسخة الأصلية وملفاتها التنفيذية محفوظة. ليس إعلان Stable.

الإعداد الأصلي عند الفحص: Reverse=True، AutomaticRoute=False (تعطيل متعمد من المستخدم)، LastRecall، SkipTownNpcs=True، WalkScript فارغ. لا يمكن افتراض هذه القيم نفسها وقت خطأ14:33؛ الاختيارات تغيّرت أثناء التجربة. الصورة الحالية قبل الاختبار أكدت هذه الحالة. الملف الأصلي مطابق دلاليًا للنسخة المحفوظة قبل الاختبار. اختبرنا نسخة إعداد خاصة بكلا الخيارين=True؛ لم نعدّل الإعداد الأصلي لفرض اختيار.

## الأسباب والإصلاحات المثبتة
- LoopBundle كان يحوّل انتظار ItemUse آخر بعد10ثوانٍ إلى _returnBlocked دائم؛ Start لا يعيد فحص الحجب عندما يصل ACK متأخر. الآن انتظار مستقل في المسار نفسه يعاد تقييمه كلTick، دون إرسال Reverse أو مشي، ودون مسحUnknown. Stop يلغي انتظار سير العمل فقط.
- ReverseReturnPolicy قد يثبت الانتقال واستهلاك عنصر واحد رغم فقدACK، ثم ينهي سياسته دون إزالة الحجز العالمي لذلك الطلب. الآن يُنهى الطلب الوحيد المطابق فقط بدليل native transfer + exact consumption، بحالة CompletedByState منفصلة عنACK؛ الطلبات المتداخلة/الغامضة تبقى محمية.
- رفض تخطيط Global كان يتخطى Walkscript الموجود. الآن يُجرّب السكربت المحدد بعد فشل التخطيط فقط، وبفحوصه المعتادة؛ لا fallback بعد انتقال مجهول أو تنفيذ جزئي. Reverse يظل الأول عند تفعيل الخيارين، ولا تفعيل صامت لأي خيار.
- Reverse يعيد فحص Action وPendingAction تحت قفل الإرسال القائم؛ PendingAction لمهارة ليس فشل Navigation أو ItemUse. لا نظام حجز إضافي.
- DescribePending يسجل خانة/ItemID/Code/عمر الطلب عند الانتظار، دون حسابات أو حمولة. السجل القديم في العملية12728 لا يحتوي هذه الهوية أوB04Cmetadata؛ لا يمكن تحديد العملية القديمة بدقة أو نسبتها إلىFellow/Reverse. آخر Use[0] مرئي لا يثبت السببية. لم نمسح الطلب القديم أو نكرر نتيجته المجهولة؛ استُخدمت جلسة جديدة مع بيانات سيرفر حديثة للاختبار المصرح.

## التحقق
MSBuild كامل للمرشح:0errors/222warnings موجودة؛ البناء التزايدي النهائي0errors/0warnings. Reverse/Return regression46/46 في حزمةDaily mock: أولوية الخيارين، حجبGlobal، lateACK/reject/timeout،Stop، عدمتكرارReverse، عدممشيتعارض، حجز ينتهي بالدليل الصحيح فقط، واستقلال حفظ الخيارات. لا إعادة لاختباراتPet/Recovery الطويلة.

LIVE علىTheOnly: المرشح النهائيPID4152/client21760، RigidReady14:56:45، الخيارانTrue ظاهران فيواجهةTraining. START14:58:04؛ طلبReverse واحد14:58:06، B04CACK؛ انتقال واستهلاك لفافة واحدة والوصول لمنطقةالتدريب14:58:10؛ ثم هجوم nativeمقبول. STOP14:59 تقريبًا، START BOT/Ready مؤكدة بصريًا14:59:14، العمليتانResponding=True والجلسة محفوظة. لم يُستدعGlobal أوWalkscript في هذه التجربة لأنReverse نجح. مساراتlateACK وmanual fallback عندGlobalUnavailable مختبرةOffline، وليست إثبات رحلةWalkscript حية جديدة. لا تجربةBaghdad طويلة ولا اختباراستقرار30/60دقيقة.

الأدلة: artifacts/ReturnPending/return-live-evidence.log، artifacts/returnfix-final-regression.log، artifacts/returnfix-final-build.log، OriginalSettingsBeforeLive. ملفTheOnlyLiveUser خاص ولا يدخل الحزمة العامة. لا جلسة ثانية أو تغييرSQL/الخادم/العميل الأصلي/مرجعFunSro.

## تقدم الملاحة المحفوظ
RefOptionalTeleport كان يتجاهل الإحداثيات والشروط. صُحح تحميل39صفًا أصليًا بوحداتها المحلية وترتيبX/Z/Y؛ التطابق معTeleportDataلبغداد أكدالارتفاع والوحدات، مع رفضNaN/صفناقص/Regionتالف. هذه وجهاتReverse فيOasis/FunSRO، وليست وصلاتNPC مستقلة.

وُجد بديلNPC أصلي: STORE_KARK_TO_MONG_GATE، Gate253→254، رسم0 ومستوى116–999 فيالبيانات. NavMeshالقائم أثبت بغداد22618→22101 (21نقطة) ثم وصول20815→Phantom19025 (22نقطة). عيبWorldNavigationPlanner: مكوّن المناطق الطوبولوجي لا يثبت اتصال نقطتيالمشي، وكان يخفي بوابة مفيدة داخل المكوّن نفسه. أضيف فحص16وصلةnativeمرتبة بحد أقصى داخل المخططالقائم، باستخدامWalkوالمنفذالحاليين؛ لا تغييرNavMesh/Raycast ولاWaypointsمخمنة. المسار بغداد→Phantom الكاملOffline ناجح47/47؛ ليس إثباتHotan→أي وجهة أوكلالمناطق. لا تجربةحيةلهذاالمسار. قيدGlobalفيDaily محفوظ حتى الاعتماد؛ Automatic المحلي وReverse والسكربتات مستقلة عنه.

الملفات: RefOptionalTeleport.cs، WorldNavigationPlanner.cs، LoopBundle.cs، ReverseReturnPolicy.cs، ItemUseEvidence.cs، InventoryItem.cs؛ الاختبارات NavigationLinkProbe.cs وReverseFallbackProbe.cs. الحزمة تشمل المصدر/AGPL والإسناد، PublicUserفارغ،SHA256وRollback. Unknownحقيقييبقىمحجوبًاحتىدليلأصلي؛ ليسTimeoutإذنًالإعادة.