# Splash beta.3 — إصلاح التخطيط والتحقق البصري — 2026-10-30

## السبب والإصلاح

قيود Designer القديمة Minimum/MaximumSize527×282 كانت تمنع ClientSize521×390 من التحقق. PictureBox للصورة16:9 أُعطي ارتفاع293، بينما progressLoading533×290 يبدأ عندY40 ويغطي التصميم. label2 يكرر اسم المنتج الموجود أصلًا في الرسم، والإصدار مخفي/مختلط مع الإسناد.

دون تعديل Designer أو ملفات المشاريع: SplashScreen.cs يزيل القيود القديمة بعد InitializeComponent ويستخدم TableLayoutPanel، صورة Zoom منفصلة عن الإصدار والتحميل وشريط تقدم ضيق والإسناد. خلفية كحلية وحدود ذهبية، اسم المنتج داخل الرسم فقط. الإصدار من AssemblyInformationalVersion عبر Program.AssemblyVersion؛ ليس رقمًا مكتوبًا في شاشة العرض. الحجم المفضل مشتق من16:9 مع مساحة سفلية، ومحدود بمساحة العمل. معاينة صريحة previewOnly لا تقرأ Profile ولا تهيئ Kernel/اللعبة.

Dependencies/Branding/splash.png أصبح نسخة مطابقة ببتاتها للرسم المعتمد branding/approved/04_Splash_and_UI/FunSRO_Splash_1600x900.png، وليس شعارًا معادًا إنشاؤه. SHA256581CEC70549D4EAA66DF49FA6F75B6120AE919B360D61D3BAE36FD820AE8D418. PNG السابق1200×675 محفوظ للرجوع. About/Plugins/محركات التدريب لم تتغير.

## التحقق الفعلي وحدوده

MSBuild للتطبيق وHarness نجح، مع تحذيرات nullable موروثة في SDUI/NavMesh. SplashPreviewProbe عرض النموذج الحقيقي مستقلاً Offline، دون Main أو ملف شخصية أو GameData/Client.18 تحققًا نجح: ربط الصورة الأصلية1600×900، Zoom، عدم تداخل/قص عناصر الشريط السفلي، الإصدارv0.1.0-beta.3 والإسنادFunSro / RSBot • AGPL-3.0، عند معاملات تكبير1/1.25/1.5.

التقطت أداة Windows Computer Use صورة فعلية للنافذة المعروضة: الشعار كامل والإطار واضح، لا اسم مكرر ولا شريط يغطي الرسم، الإصدار والإسناد منفصلان. هذه لقطة شاشة فعلية في مخرجات الأداة داخل المحادثة. DeviceDpi في عملية المعاينة96؛ هذا لا يثبت إعداد Scale الفعلي للنظام أوPerMonitor DPI للتطبيق. ملفات Evidence/splash-layout-*.png هي DrawToBitmap للتخطيط وليست لقطات شاشة Windows.

DPI125% و150% الفعليان، Windows Text Scaling ودقات شاشة فعلية مختلفة: **لم تختبر**؛ لا ادعاء باعتمادها من المحاكاة. فشل Harness الأول بسبب اختلاف نسخة InformationalVersion عند إلحاق Git metadata بأمر البناء المخصص؛ أُعيد البناء بخيار المشروع IncludeSourceRevisionInInformationalVersion=false ثم نجحت18/18. لم يُخفَ فشل الإصدار.

## الناتج والحفظ

نفس beta.3/build2.11.1.2 في artifacts/ExpBaseBeta3Login/CandidateFixed، لم يجر تشغيل ملفاتها قبل استبدالها. أُحدث FunSro.dll وPNG والمصدر المقابل وManifest؛226 ملفًا تحقق منها. تفاصيلSHA في artifacts/SplashValidation/audit.json. لا ZIP إضافي أو رقم إصدار جديد أو تحديث إلكتروني. النسخة السابقة الكاملة للملفات المتغيرة والمصدر/Manifest في artifacts/SplashValidation/Rollback، والإصداراتbeta1/beta2 وZIP beta3 السابق محفوظة. لا تغيير لحسابات أو إعدادات أو جلسة TheOnly19360/client23360، ولا دخول أو تدريب في هذا الاختبار.

يبقى قبول beta.3 الوظيفي غير مكتمل: AutoReconnect الحي ومسار مدينة موثق والعودة ودورة التدريب وSTOP أثناء الحركة. تفويض ExpBase السابق قائم ضمن حدوده؛ إصلاح Splash لا يعد إثباتًا لهذه المسارات ولا Stable.
