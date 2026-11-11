# FunSRO Bot — Brand Kit / حزمة الهوية البصرية

## الهوية المعتمدة
- الاسم الظاهر: **FunSRO Bot**.
- الشعار: حرف F ذهبي داخل درع كحلي، وخط حركة فيروزي.
- الألوان: Navy `#0A1C31` / Gold `#E8C77E` / Turquoise `#4DF3E5`.
- التصميم أصلي ولا يستخدم علامات Silkroad أو FunSro أو RSBot المحمية.

## الملفات
- `01_Vector_Source/`: ملفات SVG قابلة للتعديل للأيقونة والشعارات والافتتاحية.
- `02_App_Icons/FunSRO_Bot.ico`: أيقونة Windows متعددة المقاسات (16، 24، 32، 48، 64، 128، 256).
- `02_App_Icons/*.png`: نسخ أيقونة PNG من 16 إلى 1024.
- `03_Logos/`: شعار أفقي بخلفية شفافة، نسخة داكنة ونسخة فاتحة.
- `04_Splash_and_UI/`: صور Splash 1600×900 و1200×675.

## تعليمات Codex — التطبيق على FunSRO_FunSro_Fork
1. لا تعدّل المرجع العامل `E:\SRO\FunSro-full-2.11.0-app` ولا مشروع FunSRO القديم.
2. لا تُلغِ التعديلات غير المكتملة: اقرأ `git status` و`git diff` أولاً، ولا تستخدم `reset --hard` أو `checkout` لإزالة عمل Codex السابق.
3. انسخ ملفات هذه الحزمة إلى مجلد أصول مناسب داخل `E:\SRO\ISRO_R_PROJECT\06_Tools\FunSRO_FunSro_Fork` بعد فحص مسارات المشروع.
4. في المشروع التنفيذي `Application/FunSro/FunSro.csproj` تحقق من إعداد `<ApplicationIcon>` واجعله يشير إلى النسخة الجديدة `FunSRO_Bot.ico` بالموقع الصحيح. لا تغيّر أسماء الـNamespaces أو AssemblyName أو IDs بلا اختبار توافق الإضافات.
5. حدّث Icon للنوافذ، tray، About، splash، وإعدادات اختصار Windows. أعد إنشاء الاختصار أو حدّث IconLocation ثم حدّث Windows Icon Cache إذا لزم.
6. لا تكتب فوق ملفات `LICENSE` أو `THIRD_PARTY_NOTICES`؛ أبق الإسناد إلى FunSro/RSBot والالتزام بترخيص AGPL.
7. تحقق من x86 / .NET 8، ومن اكتشاف 17 Plugin و7 Botbases (إن ظلت أعداد الحزمة نفسها) بعد البناء.
8. اختبر أيقونة EXE، زر Alt+Tab، taskbar، tray، splash، About، والاختصار، في النسخة المستقلة فقط.
9. استمر بإصلاح Kill Counter والتدقيق اللغوي الجاريين واحفظ ملفات التوثيق؛ لا تبدأ تسجيل دخول أو قتال جديد من أجل تغيير الشعار.

**ملاحظة:** الحزمة أصول بصرية قابلة للتطبيق، وليست نسخة من البوت أو مثبّتًا جاهزًا.
