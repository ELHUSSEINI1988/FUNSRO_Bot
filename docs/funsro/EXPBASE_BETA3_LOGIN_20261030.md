# ExpBase beta.3 — نتيجة المحاولة الوحيدة وإصلاح بدء العملية

التاريخ: 2026-10-30، توقيت الكويت. النتيجة: **فشل بدء العميل قبل المصادقة؛ الإصلاح اجتاز Offline فقط، وليس قبولًا حيًا.**

## المحاولة المصرح بها

شُغّل FunSRO beta.3 مرة واحدة PID2292 من dist/FunSRO-Bot-v0.1.0-beta.3. بصمة EXE: 6F19BFF5BB9A1737EB42640FEDCFF042FF42214A57199ADB99AC1D4EBCDB2256. استُخدم ملف ExpBase مستقل مع تعطيل Training والحركة وNPC وSort والحماية الآلية وإعادة المحاولة. نُسخت بيانات الاعتماد المشفرة بصورة معتمة، دون استخراجها أو تسجيلها. بقيت ملفات ExpBase الأصلية الستة مطابقة لبصماتها.

09:07:23 StartingClient؛ 09:07:29 فشل برسالة ERROR_PARTIAL_COPY ثم ManualInterventionRequired / ClientStartupFailure، attempt=1 وretryTick=0. تغير generation خاص بمرحلتَي التحضير والبدء، وليس تكرار محاولة. لم يصل إلى Gateway أو المصادقة أو Ready، ولم تُنفذ أعمال لعب. لا محاولة أخرى بعد الفشل.

جلسة TheOnly: bot19360/client23360، كلاهما Responsive وبوقت البدء الأصلي عند الفحص النهائي. لم نتدخل فيهما. لا يوجد عميل جديد متبقٍ بعد تنظيف فشل StartCore؛ بقي تطبيق الاختبار الفاشل مفتوحًا دون اتصال، ولم تُستبدل ملفاته.

## السبب المثبت وحدود الدليل

أضافت نسخة beta.3 فحص IdentityOf بين إنشاء العميل بحالة CREATE_SUSPENDED وبين ResumeThread. يعتمد الفحص على Process.MainModule، الذي يحتاج معلومات وحدات المحمّل غير المهيأة بعد. أعادت عملية اختبار Windows x86 مملوكة ومعلقة الخطأ نفسه:

System.ComponentModel.Win32Exception (299)، HResult=0x80004005؛ NtProcessManager.EnumProcessModulesUntilSuccess → Process.get_MainModule → ClientManager.IdentityOf.

حُفظ Stack Trace الاختبار في suspended-before.log. تطابق الرسالة وترتيب الكود يحددان خللًا قابلًا للإعادة؛ لم يسجل التطبيق الفاشل Stack Trace حيًا، فلا ننسب إليه مكدس الاختبار باعتباره مكدسه المسجل.

## الإصلاح المحدود

- ClientRecoveryOwnership.cs: استبدال تعداد الوحدات باستعلام QueryFullProcessImageNameW وGetProcessTimes عبر مقبض واحد محدود PROCESS_QUERY_LIMITED_INFORMATION. التخلص من المقبض، والإبقاء على فحوص PID/وقت البدء/المسار/المالك/Ready.
- ClientManager.cs: إضافة نوع الاستثناء وHResult والرمز الأصلي وStack Trace لأخطاء بدء العميل؛ دون command line أو بيانات مصادقة.
- SuspendedIdentityProbe.cs وProgram.cs: اختبار عملية Windows معلقة غير حساسة، والتأكد من تنظيفها. لا تشغيل لعبة أو حقن أو شبكة ضمن الاختبار.

واجهة Windows الموثقة: https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-queryfullprocessimagenamew . تسمح بحق PROCESS_QUERY_LIMITED_INFORMATION؛ لم تُضف صلاحيات أعلى أو تغييرات إلى المحمّل أو الحماية.

## التحقق والناتج

- إعادة إنتاج العيب الأصلي: PASS، خطأ299 ومكدسه، ثم خروج العملية الاختبارية.
- الإصلاح: 10/10 تشمل هوية العملية المعلقة ورفض PID/بدء/مسار/مالك مختلف وحماية Ready والتنظيف.
- Regression الاستعادة والوقف والجلسات: 93/93 PASS. MSBuild المتأثر ناجح، وgit diff --check للملفات المعنية ناجح.
- النسخة المصححة: artifacts/ExpBaseBeta3Login/CandidateFixed، دون تثبيت أو تشغيل عميل جديد؛ المصدر المقابل محدث، 226 ملفًا في Manifest تم التحقق منها، User فارغ.
- Core SHA256: A8804D311A15F156C133C9E6996AAFF099678A8985D14D65776405A0E12FA53D.
- بقي ZIP المرشح الأصلي الفاشل دون تغيير: 1F205D061ED4BB2659021FCB3441C58F09113831627AC8D1FA25F28543FA3556. لا يُستخدم بوصفه نسخة الإصلاح. لم ننشئ ZIP آخر أو رقم إصدار جديدًا. beta.1/beta.2 محفوظتان والتحديث الإلكتروني معطل.

الاعتماد الحي للمصحح **غير مثبت**. الموافقة الوحيدة استُخدمت؛ أي إعادة فتح/دخول تحتاج موافقة مستقلة جديدة محددة، دون Training أو حركة أو NPC أو إعادة محاولة. لا حاجة لإعادة بناء محركات القتال أو تغيير إعدادات TheOnly. ملفات الأدلة المحلية: result.json، startup-sanitized.txt، suspended-before.log، suspended-after.log، recovery-after.log، fixed-candidate-audit.json داخل artifacts/ExpBaseBeta3Login.
