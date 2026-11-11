# FunSRO Bot

Local derivative of [TNBot](https://github.com/ncthi33/TNBot), upstream commit
`367c8ad687970636ee0ac91094876e1e33d70042`, modified 2026-10-28. Preserves TNBot/RSBot authorship,
AGPL-3.0 and `THIRD_PARTY_NOTICES.md`. The source is this checkout.

WinForms / .NET 8 Windows x86. Internal TNBot names are retained for plugin compatibility. The
visible product is FunSRO Bot.

- Build: `build.ps1 -DoNotStart -Configuration Release`
- Offline acceptance: `tools/funsro/Test-Offline.ps1 -GameDirectory <client>`
- Start offline: `Start-FunSRO.ps1`
- Start the configured ExpBase client: `Start-FunSRO.ps1 -Online`, or the desktop shortcut
  **FunSRO Bot - ExpBase**

The profile is locked against duplicate instances. The shipped ExpBase template starts with
automated login and bot start turned off; the user starts combat explicitly.

Never distribute runtime `User/`, `Instances/` directories, account stores or logs. The template
under `profiles/ExpBase` has no credentials. Upstream automatic updates are disabled for this local
fork; the update model is documented in `docs/funsro/UPDATE_ARCHITECTURE.md`.

Full documentation: [README.md](README.md) · [SECURITY.md](SECURITY.md) ·
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [docs/VERSIONING.md](docs/VERSIONING.md).

تم إثبات دخول ExpBase وظهور Ready فعليًا. القتال الآلي لم يُختبر في هذا الفرع بعد. النتائج والحدود في docs/DEVELOPMENT_CHECKPOINT.md. المشروع السابق محفوظ مستقلًا.
