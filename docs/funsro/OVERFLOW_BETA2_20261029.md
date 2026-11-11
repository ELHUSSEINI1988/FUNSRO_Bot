# TheOnly Overflow — إصلاح beta.2 المرشح

التاريخ: 2026-10-29. **الإصلاح مثبت Offline، ونسبة الاستثناء الحي إليه غير محسومة.**

## النسخة والجلسة

TheOnly تعمل من `dist/FunSRO-Bot-v0.1.0-beta.1/FunSRO Bot.exe`، PID25784، والعميل PID18672. تطابقت بصمات EXE وFunSro.dll وCore وSDUI مع manifest الإصدار. الواجهة تعرض `STOP BOT / Attacking`. لم نضغط Continue أو Quit أو Stop أو Sort، ولم نغلق الجلسة أو نسجل دخولًا جديدًا.

نافذة Overflow غير ظاهرة الآن. أكد المستخدم حدوثه أثناء تحميل الشخصية. ملفات Exceptions الموجودة آخرها قبل بدء العملية الحالية ولا تحتوي Overflow؛ أخطاء InvalidCast فيها تاريخية ولا تنسب لهذا الحادث. حدث Windows.NET1023 يتحدث عن غياب FunSro.dll عند تشغيل EXE من ZIP مؤقت، وهو سبب منفصل.

## العيب المثبت والحدود

اختبار على **SDUI.dll الحقيقي من beta.1** أعاد نفس الرسالة:

```
System.OverflowException: Overflow error.
HResult: -2146233066
System.Drawing.Graphics.CheckErrorStatus(Int32 status)
System.Drawing.Graphics.FillPath(Brush brush, GraphicsPath path)
SDUI.Controls.ProgressBar.OnPaint(PaintEventArgs e)
```

المدخل الاصطناعي هو Value=Int64.MaxValue وMaximum=1 وعرض400px. ينتج الكود القديم عرض رسم يقارب3.69e21px، خارج نطاق GDI+. لا InnerException داخل Overflow نفسه؛ استُخرج من غلاف Reflection. لا رقم سطر Runtime في Release؛ موضع المصدر هو OnPaint عند بناء rectValue وFillPath.

`Character.OnExpUpdate` كان يضع Value قبل Maximum، مما يسمح بحالة انتقالية أثناء التحميل. لذلك هذا **عيب رسم مثبت ومتسق مع وصف المستخدم**، لكنه ليس إثباتًا قاطعًا أن Popup الحي جاء من Stack نفسه؛ تفاصيل الاستثناء الحي غير متاحة. اختبارات HP كبيرة وExperience كبيرة ضمن حد صحيح نجحت أيضًا على النسخة القديمة. لم يثبت أن Gold أو Inventory أو Packet parsing سبب الخطأ.

## الإصلاح

- `SDUI/Controls/ProgressBar.cs`: حساب نسبة الرسم بـdouble وتقييد عرض المسار بين0 وWidth. بيانات Value/Maximum الأصلية لا تتغير؛ لا تصفير للخبرة ولا catch عام.
- `Application/FunSro/Views/Controls/Character.cs`: وضع Maximum قبل Value في OnExpUpdate.
- `tools/phase8/InstanceProbe/OverflowProbe.cs`: إعادة الإنتاج واختبارات الحدود.
- `version.json` و`build.ps1`: Product0.1.0-beta.2، وBuild/File2.11.1.1، مع Engine2.11.1 وAssembly2.11.1.0 وSchema1 محفوظة.

مصادر Sort وCombatEvidence وAttack وBuff مطابقة byte-for-byte للمصدر المقابل لـbeta.1. لا تغيير لمحرك القتال أو إعدادات الشخصية أو البروتوكول.

## الاختبارات

| الفحص | النتيجة |
|---|---|
| إعادة الإنتاج beta.1 | نفس Overflow في حالة Value كبير وحد مؤقت1 |
| Beta.2 UI boundaries |6/6 PASS: HP كبير، EXP كبير صحيح، Value قبل Maximum، سالب، حد صفر، وقيمة أعلى من الحد؛ raw values محفوظة |
| Inventory Sort |15/15 PASS Offline، ومنها31 دمجًا متتابعًا |
| Product UI |33/33 PASS؛ scale منطقي وتبديل لغة، وليس تحميل TheOnly حيًا |
| البناء المعزول |0 أخطاء و221 تحذيرًا موروثًا |
| حزمة التحديث |226 ملفًا وبصمات ZIP سليمة، وUser فارغ |

الأدلة: `artifacts/overflow-ui-before.log` و`overflow-ui-after.log` و`overflow-sort-regression.log` و`overflow-beta2-ui-tests.log`. التشخيص المنظم في `artifacts/OverflowValidation/diagnosis.json` و`beta2-update-audit.json`.

## Sort والتحديث

Sort الحي لم يُنفذ. Move0، Ack0، ConfirmedMerge0. لم تُجمع مقارنة مخزون أو نتيجة Busy Flag، ولا ادعاء بسلامة كميات بعد عملية لم تحدث. القتال نشط والإصلاح غير محمل في العملية الحالية، لذلك لم تتوفر شروط التجربة الآمنة.

النسخة المستقلة: `dist/FunSRO-Bot-v0.1.0-beta.2`.

حزمة التحديث المحلية الواحدة، بمسارات داخلية flat:
`dist/FunSRO-Bot-v0.1.0-beta.2-update.zip`.

الحجم **9767560 بايت**. SHA256:
`62390F2FCD04554CC101D85A3B044445EEE378A369C628810FBA5BF5136D7E28`.

الملف `FunSRO-Bot-v0.1.0-beta.2-update-manifest.UNSIGNED.json` **قالب ناشر غير موقع**؛ لا يطبقه المحدّث قبل توقيع معتمد ومفتاح عام موثوق. لم نخترع مفتاح إنتاج أو مصدر تحديث. الشبكة معطلة، وbeta.1 وحزمتها وRollback محفوظة. لم تُستبدل ملفات التطبيق النشط. الحالة Beta، وليست Stable. ظهور إشعار Windows بصريًا لم يُختبر مجددًا.

## الإجراء المطلوب لاحقًا

يلزم تفويض مستقل لإيقاف Training بأمان، وإغلاق نسخة TheOnly المعنية/عميلها عند الحاجة، ثم تشغيل النسخة المصححة ومحاولة دخول واحدة. بعد التحقق من عدم عودة الاستثناء وReady والهوية والمخزون والأكوام المؤهلة، يمكن استكمال ضغطة Sort الواحدة غير المستخدمة. لا إعادة محاولة تلقائية. إذا ظهرت نافذة الخطأ مجددًا، تُترك مفتوحة لاستخراج Details دون Continue/Quit تلقائيًا.

لا تعديل للسيرفر أو SQL أو المرجع أو المشروع القديم أو العميل الأصلي أو Defender/UAC، ولا Push/Reset/Clean. عدادات Clientless24/24 و14/14 و46/46 ثابتة.
