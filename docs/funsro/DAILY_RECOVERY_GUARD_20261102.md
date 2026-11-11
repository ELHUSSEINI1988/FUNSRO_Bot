# Daily RecoveryGuard RC — 2026-11-02

Product v0.1.0-beta.3; engine 2.11.1.2. Git HEAD 2593e8e; existing working tree preserved. All work used E. No reference FunSro, production server, SQL or original client modification.

## Proven fixes
- LoopBundle.BlockReturnToTraining now stops the actual bot when a terminal route cannot execute, rather than leaving Running with no work. Bootstrap.Tick logs exception type/stack and stops instead of repeatedly swallowing a fatal tick failure. This addresses proven false-running paths, not every possible intermittent attack stall.
- LoginRecoveryPolicy recognizes temporary startup/network/initialization/maintenance failures as recoverable under existing backoff/limits. LoginRecovery defers while client startup is active, disconnects only a matching failed non-Ready attempt, then closes its owned client and verifies exit before restart. Invalid credentials, bans, verification and unknown authentication responses remain manual intervention.
- ClientRecoveryOwnership pins process identity on the opened kernel handle before graceful close. A reproducible metadata query race during process teardown failed the graceful test before this change; after correction all 27 cases pass. Ownership, connection, Stop and PID/start-time/executable guards remain enforced before force termination.
- Client/Server socket callbacks reject stale proxy generations; client receives bind socket, protocol and buffer to that connection. Handshake failure disconnects the owning connection and leaves restart to existing recovery, avoiding parallel startup. Encryption and packet CRC/count unchanged.
- Explicit Start re-arms configured AutoStart recovery after Stop; disabled AutoStart remains disabled. No separate login engine/service was installed.

Changed runtime files: Botbases/FunSro.Training/Bootstrap.cs; Bundle/Loop/LoopBundle.cs; Library/FunSro.Core/Components/{LoginRecoveryPolicy,ClientRecoveryOwnership}.cs; Library/FunSro.Core/Network/Socket/{Client,Server}.cs; Plugins/FunSro.General/Components/LoginRecovery.cs. Existing WalkProbe/LoginRecoveryProbe regression files extended. No Designer/project/solution edits.

## Verification
- Full isolated Release build: 0 errors, 222 existing warnings; affected final incremental builds 0 errors.
- Walk regression 58/58; owned shutdown 27/27; login/training policy 139/139; recovery settings 13/13. Evidence: artifacts/daily-recovery-walk.log, daily-owned-shutdown-after.log, daily-recovery-policy-final.log, daily-recovery-resume-final.log.
- Release audit PASS; final manifest 230 entries, zero missing/length/SHA256 mismatches. Public User empty, encrypted account data not packaged; corresponding source/license included.
- LIVE first short combat: 13 targets defeated and 13 player-credited kills observed in Statistics, followed by Stop/Ready.
- Earlier recovery attempt failed handshake; owned client 14568 resisted graceful close, was safely terminated after 5 seconds and exit verified before next launch. Next authentication returned unknown code 6 and correctly stopped for manual intervention. Code 6 cause is NOT established and not arbitrarily mapped to transient failure.
- After socket corrections, bounded LIVE recovery: client 8336 disconnected 21:14:51; replacement 23188 returned Ready 21:15:19 in same bot 1696. 28 seconds including configured 10-second delay. No automatic credentials/bans bypass.
- Final normal installation: bot 16512/client 19168, both responsive at 21:27; TheOnly native training active using original settings, logs show continued target changes. No long stability acceptance test. Original AutoStart=True, Reverse=True and Automatic=True preserved.
- Old point22 two-waypoint LIVE test remains unproven: current TheOnly is in Abundance Ground, not that source. No repeat Baghdad journey or new global-route acceptance claim.

## Delivery / rollback
Final folder: dist/FunSRO-Bot-v0.1.0-beta.3-Daily-RecoveryGuard-RC-20261102.
EXE SHA256: 6F19BFF5BB9A1737EB42640FEDCFF042FF42214A57199ADB99AC1D4EBCDB2256.
Core SHA256: 21B570515B94F96440A1ECA21E47215CCA5105D4AF33566806D98FEEE29B822D.
Both desktop FunSRO shortcuts target this candidate with --launch-client and the ORIGINAL external User directory in dist/FunSRO-Bot-v0.1.0-beta.3-BlockedTileGuard-RC-20261102/User. Retain that directory: it holds private user settings/account data, not a distributable package.
Previous releases retained; shortcut backups in artifacts/DailyRecovery/Rollback and selective original settings snapshots in artifacts/DailyRecovery/OriginalSettings. Roll back only after closing the owned session, restore saved shortcut/previous executable with the same User directory. Never overwrite active DLLs.

Status: usable Daily RC for verified native training/recovery. Not universal Stable: all intermittent stall causes and full global navigation are not proven. Temporary failures retry with configured backoff until Stop or existing safety/manual-intervention limits. No promise of unlimited retries for invalid credentials/unknown auth outcomes.
