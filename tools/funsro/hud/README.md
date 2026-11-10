This is the source for the experimental external HUD observer's sign validation.
It is not enabled in Daily RC and does not send movement or access game memory.

`hud_preprocess.py` verifies an isolated minus in CURRENT native HUD pixels,
anchored to the current axis colon. It rejects a weak/missing sign instead of
using a previous position. Positive requires a full-height digit in the native
positive slot. Wider Y text is anchored by its current colon, not an old offset.

`hud_decode.py` uses the existing WinRT OCR's digits with that pixel sign evidence.
An underscore in OCR never supplies a sign. An explicit contradictory sign,
uncertain digit, missing label, conflicting scales or stationary-frame changes
rejects. Current stopped-server fixes are checked separately; intermediate B021
source data is not labelled final arrival. No calibrated accuracy percentage is
claimed.

The existing observer uses Sky native-client capture, an exact 1282x987 window,
ROI (1164,54)-(1274,66), existing Pillow preprocessing and existing
`artifacts/ClientHudFeasibility/SampleOcr.exe` at 4x/6x. Each accepted observation
requires two matching fresh frames and an unchanged owned client. Other geometry
is unsupported. No new OCR model or capture engine is provided here.

Run `python tools/funsro/hud/test_hud_sign.py` from the repository root using the
retained real-frame fixtures under `artifacts/HudAutoObservation`. The 17 focused
checks passed. Positive and four-digit layout cases are derived fixtures, not
live positive-region evidence; the positive OCR fixture may safely reject.
Missing fixtures/host are a prerequisite failure, never a passing test.

The sign fix passed a new four-waypoint live segment. Its independently read end
was (-8688,-802). The NEXT segment failed native rounding-margin preflight and
was not sent. Consecutive unattended navigation/Stable/Daily promotion is not
accepted. See the latest DEVELOPMENT_CHECKPOINT.md and AutoHudSignFix evidence.


Final reliability decision (2026-11-04): run
`python tools/funsro/hud/test_hud_capture_reliability.py` for the bounded retained-frame
acceptance evidence. Four safety/forensic assertions passed; HUD acceptance FAILED.
Two real historical frames agree, but the newer clear frame has ambiguous OCR digits.
A black startup ROI is already rejected before OCR. These files are never fresh live
observations. No further reader changes or live motion are authorized by a passing
historical fixture; Daily remains unchanged and navigation experimental.
