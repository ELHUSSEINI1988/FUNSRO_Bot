# FunSRO Bot 2.11.1 — تقرير الإصدار المستقل

> تحديث لاحق: البصمة والحالة الحالية في `../FINAL_RELEASE_ACCEPTANCE_2.11.1.md`. هذا التقرير يوثق الحزمة الأولية المحفوظة قبل إصلاحي General المحدودين؛ لا يُستخدم كبصمة للحزمة الحالية.

تاريخ الإغلاق: 2026-10-29 (الكويت). الحالة: **بناء وحزمة واختبارات Offline ناجحة**. هذه ليست إعادة اعتماد حي للقتال أو اختبار DPI فعلي على ثلاث شاشات.

## النتيجة المسلّمة

- الإصدار: `dist/FunSRO-2.11.1-Release/FunSRO Bot.exe`.
- الحزمة: `dist/FunSRO-2.11.1-Release.zip`، الحجم **9805977 بايت**.
- SHA256: `8AE6D47A790B7ECE951CEAB3B292E8EE4AF1DAA972A18C1B76941447CF267B2E`.
- فُحصت بصمات جميع ملفات manifest البالغ عددها **222** داخل ZIP النهائي نفسه؛ لا ملفات غير مدرجة باستثناء manifest ذاته.
- حزمة 2.11.0 السابقة محفوظة دون تغيير؛ بصمتها `F8F15B5F32B8B45674EA60C4D8CDE4B7A1FE18177377404577D264A1C4C19982`.
- اختصاران جديدان على سطح المكتب: `FunSRO Bot 2.11.1` و`FunSRO Bot 2.11.1 - Offline Preview`؛ تحققت الأهداف والوسائط وحُفظت اختصارات الإصدارات السابقة. لم يُشغل الاختصار Online.
- يتطلب التشغيل **.NET 8 Desktop Runtime x86**؛ الحزمة مستقلة عن تثبيت FunSro المرجعي، وليست self-contained.
- إشعارات AGPL وإسناد FunSro وRSBot والمصدر المقابل محفوظة. الأسماء الداخلية لـPlugins/Botbases والـLoader لم تتغير.

## السبب الجذري والإصلاحات

### Minimap

المسار القديم احتفظ بكائن Graphics/BufferedGraphics مرتبط بمقبض نافذة قابل للتلف؛ إعادة إنشاء HWND أو الرسم لاحقًا قد يصل إلى HDC غير صالح. أصبحت `Plugins/FunSro.Map/Views/Main.cs` ترسم باستخدام `PaintEventArgs.Graphics` الحالي فقط، دون الاحتفاظ برسومات النافذة أو Dispose للكائن المستعار. أُصلح التخلص من الصور والأقلام والصور المدورة، والإبطال عند Resize وDPI وHandle recreation، والحالة Offline وغياب الخريطة. الأخطاء تسجل مرة محدودة بدل catch فارغ. تحقق فعلي لرسالة خريطة فارغة واضحة دون علامة X حمراء؛ لا دليل جديد هنا على دورة خريطة داخل جلسة لعب.

### Localization وStatistics

المشكلة كانت مركبة: fallback فيتنامي في ستة calculators، مفتاحان مفقودان، وعدم تحديث عناصر الإحصاءات الديناميكية عند تغيير اللغة. لم تكن مشكلة SDUI واحدة فقط.

كل الملفات في الجدول تحت `Plugins/FunSro.Statistics/Stats/Calculators/Static/`؛ المجموعة `FunSro.Statistics` والموارد `Build/Data/Languages/FunSro.Statistics/{en_US,ar_AR}.rsl`. العمودان الأخيران قيم Runtime التي تحققت باختبار العرض.

| المصدر | Localization key | سبب الحالة السابقة | English | العربية |
|---|---|---|---|---|
| Accessories.cs | Calculators.Accessories.Label | fallback فيتنامي | Accessories looted | الإكسسوارات المجمعة |
| Armors.cs | Calculators.Armors.Label | fallback فيتنامي | Armor looted | الدروع الملبوسة المجمعة |
| Elixirs.cs | Calculators.Elixirs.Label | fallback فيتنامي | Elixirs looted | إكسيرات التعزيز المجمعة |
| Shields.cs | Calculators.Shields.Label | fallback فيتنامي | Shields looted | التروس المجمعة |
| Tablets.cs | Calculators.Tablets.Label | fallback فيتنامي | Alchemy tablets looted | ألواح الخيمياء المجمعة |
| Weapons.cs | Calculators.Weapons.Label | fallback فيتنامي | Weapons looted | الأسلحة المجمعة |
| Deaths.cs | Calculators.Deaths.Label | مفتاح مفقود | Deaths | مرات الموت |
| BottingTime.cs | Calculators.TimeBotting.Label | مفتاح مفقود | Training time | مدة التدريب |

`LanguageManager.cs` يستخدم English fallback ثم ترجمة اللغة المختارة غير الفارغة؛ إذا غاب الاثنان يعرض `[key]` ويسجل المفتاح فقط. لا fallback فيتنامي لـEN/AR. فصل cache حسب المجموعة واللغة، مع تحديث Runtime للأعمدة والمجموعات والقوائم الديناميكية. إضافة مفاتيح فعلية للإضافات المفقودة؛ ليست مراجعة 595 مفتاحًا فقط. سجل تحويل **143** نصًا موروثًا في `localization-text-migration.json`.

Statistics يحافظ على نفس controls وربط الإعدادات والعدادات، ويحدث 20 اسمًا وAccessibleName دون Reset. تمييز **Targets defeated / الأهداف المهزومة** عن **Player-credited kills / القتلات المنسوبة للشخصية** محفوظ.

كشف العرض الفعلي قصّ CheckBox واختفاء بعض Labels العربية رغم وجودها في AX: حساب AutoSize كان مختلفًا عن renderer، وLineLimit منع ظهور السطر العربي في مستطيل قصير. أصلحت `SDUI/Controls/CheckBox.cs` و`Label.cs` القياس المطابق للرسم/DPI والتخلص من الموارد. نقلت تغييرات native TextBox من OnPaint إلى دورة خصائص مناسبة. لا إعادة كتابة WinForms أو Designer.

Training ضبط المواضع بعرض النص المترجم؛ عناوين مجموعات Training وItems ومرشحات Map مترجمة دون تغيير index أو المعرفات أو نوع العنصر. أسماء المهارات وندرة الوحوش وبعض الرموز التقنية الأصلية تبقى بلغتها الأصلية عمدًا.

### جميع الشخصيات وعزل البيانات

- أزيل ExpBase الافتراضي من launcher؛ واجهة تجربة ExpBase مشروطة بخيار تشخيص صريح معطل افتراضيًا.
- المسارات الحديثة تستخدم LocalAppData؛ المسارات القديمة الصريحة/المحمولة تبقى محفوظة دون نقل تلقائي.
- إنشاء instance جديد لا ينسخ credentials أو ملفات الشخصيات ضمنيًا؛ whitelist للإعدادات العامة ونسخ شخصية فقط عبر اختيار copy-from صريح، دون autologin.data.
- حماية identifiers من traversal وملفات الإعداد التالفة، وقفل منفصل لكل instance وقفل جلسات مشترك للصيانة.
- ثلاث شخصيات اصطناعية Chinese/Bow وEuropean/Wizard وثالثة بإعدادات مختلفة اجتازت الحفظ والاسترجاع والعزل بين profiles. هذا لا يثبت اختبار ثلاث شخصيات حقيقية في السيرفر.

### التحديث المستقبلي

`Library/FunSro.Core/Update/FunSroUpdateStore.cs` يحقق محليًا توقيع RSA-PSS/SHA256 وبصمات الملفات والتبعيات والإصدار/Core API/schema/channel، ويرفض downgrade والمسارات الخطرة والبيانات الخاصة. يعمل على staging ونسخة إعدادات مع backup، مع active pointer مشترك للتطبيق والبيانات وrollback. يرفض الجلسة النشطة والتحديث المرتفع؛ لا طلب UAC أو خدمة دائمة.

التحديث الشبكي الموروث معطل وعناوينه الافتراضية فارغة؛ لم نخترع خادمًا أو مفتاح ثقة. **لم تُربط واجهة تنزيل/خادم إنتاج أو launcher يستهلك active pointer**. هذه أساسات محلية مختبرة، لا updater إلكتروني منشور. التفاصيل وحدود schema1 في `UPDATE_ARCHITECTURE.md`.

## نتائج التحقق

| الفحص | النتيجة والنطاق |
|---|---|
| MSBuild Release x86 | ناجح، البناء النهائي التدريجي 0 أخطاء/0 تحذيرات؛ البناء الكامل السابق له تحذيرات موروثة موثقة |
| محركات FunSro/CombatEvidence | 69/69 Offline |
| StableRelease | 60/60: عزل، تحديث موقّع اصطناعي، فشل/rollback، Map وGDI، SDUI |
| Product UI | 33/33: 6 layouts و24 plugin renders و3 dialogs؛ logical 100/125/150 فقط |
| Source encoding | 13756 ملفًا، UTF-8 سليمة بلا mojibake |
| Instance isolation | 32/32 |
| Legacy local update regression | 22/22؛ ليس تفعيلًا لمسار التحديث القديم في المنتج |
| Localization static | 19 مجموعة، 1066 مفتاحًا لكل لغة، parity/placeholders/empty/Vietnamese/duplicates سليمة |
| Localization Runtime | 17 واجهة، 582 ملاحظة CheckBox، 1689 finding، صفر إخفاقات؛ EN→AR→EN |
| Missing-key diagnostics | فقط fixtures المقصودة؛ لا مفتاح منتج مفقود في النطاق المختبر |
| Map resource lifecycle | 16 دورة تغيير/zoom/handle/DPI اصطناعي؛ GDI من 9 إلى 9 بعد الإحماء |
| الحزمة والمصدر | 222 بصمة حزمة، 844 ملف C# مطابق لمرحلة البناء، 991 ملف مصدر محدث |
| بيانات الحساب | 1130 ملفًا نصيًا مفحوصًا، لا دليل تسرب؛ User فارغ، لا autologin/Logs/Instances/PK2/SQL |

المطابقات النصية مع كلمة Password التي ظهرت أثناء فحص الأسرار هي مفاتيح captions في RSL، راجعت ولم تكن قيم حسابات. الفحص ثابت ومحدد النطاق؛ ليس forensic audit شاملًا لكل بايت في ملفات binary.

شُغلت النسخة النهائية فعلًا بملف Offline اصطناعي منعزل، والتُقطت وعُرضت صور Windows الأصلية للـStatistics بالعربية والإنجليزية، وكذلك Training وMap بالعربية. كل خيارات CheckBox العشرين ظهرت بأسماء صحيحة في AX؛ الجزء السفلي يحتاج scrolling بحسب حجم النافذة. الأجزاء المعطلة في الصور نتيجة Offline وعدم وجود شخصية Ready. صور اختبارات DrawToBitmap في artifacts هي renders منفصلة، ولا تُقدّم كدليل لشاشة أو DPI فعلي.

أُغلقت نافذة المعاينة الخاصة بنا وتنظفت، ولم نلمس عملية 2.11.0 الجارية أو شخصية المستخدم أو النسخة المرجعية. لا تسجيل دخول أو Training أو قتال جديد أو UAC في هذه المهمة.

## ما ثبت وما بقي

- كود CombatEvidence وTargetBundle وAttackBundle وعدادات Kills وPlayerKillsCredited وKillsPerHour مطابق نصيًا للمصدر المقابل للإصدار 2.11.0 الذي حقق 3/3 حيًا. فحص المحركات Offline ناجح؛ لا ادعاء قتالات جديدة على 2.11.1.
- لا اعتماد فعلي لشاشات DPI 100%/125%/150%؛ المتاح اختبار scale منطقي وإعادة رسم وDPI notification اصطناعي فقط.
- بنية التحديث المحلي جاهزة للتوسعة؛ نشر feed ومفتاح توقيع موثوق ودمج launcher يحتاج إعدادًا لاحقًا.
- تبديل عدة حسابات حقيقية واستقرار تشغيل طويل للنسخة الجديدة غير مختبرين حيًا.
- baseline2593e8e والتعديلات السابقة محفوظة، بلا Reset أو حذف أو Push. Clientless بقي 24/24 و14/14 و46/46، دون تغيير Clientless/World Completion.

الأدلة المنظمة: `stable-release-2.11.1-audit.json`. اختبارات المصدر في `tools/phase8/InstanceProbe/` و`tools/funsro/`، وسجلات التشغيل التفصيلية محلية داخل artifacts.
