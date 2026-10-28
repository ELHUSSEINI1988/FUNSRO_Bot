# FunSRO Bot

Local derivative of [TNBot](https://github.com/ncthi33/TNBot), upstream commit367c8ad687970636ee0ac91094876e1e33d70042, modified2026-10-28. Preserves TNBot/RSBot authorship, AGPL-3.0 and THIRD_PARTY_NOTICES.md. Source is in this checkout.

WinForms / .NET8 Windows x86. Internal TNBot names are retained for plugin compatibility. The visible product is FunSRO Bot.

Build: `build.ps1 -DoNotStart -Configuration Release`.
Offline acceptance: `tools/funsro/Test-Offline.ps1`.
Start offline: `Start-FunSRO.ps1`.
Start configured ExpBase client: `Start-FunSRO.ps1 -Online`, or Desktop shortcut **FunSRO Bot - ExpBase**. The profile is locked against duplicate instances. Auto combat is disabled.

Never distribute runtime User/Instances directories, account stores or logs. The template under profiles/ExpBase has no credentials. Upstream automatic updates are disabled for this local fork.

تم إثبات دخول ExpBase وظهور Ready فعليًا. القتال الآلي لم يُختبر في هذا الفرع بعد. النتائج والحدود في docs/DEVELOPMENT_CHECKPOINT.md. المشروع السابق محفوظ مستقلًا.
