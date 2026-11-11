# Confirmed-disconnect owned client shutdown — beta.3 — 2026-10-30

Status: FIX IMPLEMENTED; focused Offline and ExpBase LIVE recovery passed. Not a general Stable declaration.

## Root cause and narrow fix
The socket disconnect was already detected. A client left on its Disconnect screen can still report Process.Responding=true while ignoring CloseMainWindow. The previous fallback refused responsive clients (and optional ForceClose=false), returned UnsafeClientOwnership and stopped recovery. Responsiveness is not shutdown confirmation.

ClientRecoveryOwnership.cs now pins one Windows process handle for identity validation, termination and exit confirmation. It verifies PID, creation time, image path and session-owner token; graceful CloseMainWindow receives 5 seconds. After a confirmed current socket disconnect only, a still-existing exclusively owned process can be terminated on that same handle. Connected/Ready, superseded generations, Stop, wrong owner/lifetime and concurrent closure are refused. No process-name termination or PID-wide search. Restart requires actual signaled process exit. An unconfirmed timeout does not grant mandatory force permission. Existing optional force preference remains unchanged; explicit user authorization applies to the proven-disconnect cleanup path.

LoginRecovery.cs binds this permission to the current proxy and generation, no Ready, no gateway/agent/server connection, and a NetworkFailure/ClientCrash recovery cause. Proxy.cs adds source-specific disconnect logging. Automated Login authentication/selection, Training and Movement were not edited for this focused fix. All prior working-tree changes are retained.

## Focused tests
- MSBuild x86 Release Core/General/InstanceProbe successful, engine 2.11.1.2 / product 0.1.0-beta.3 unchanged.
- owned-shutdown: 27 checks PASS, real benign owned Windows fixture processes: graceful exit, close-refusing responsive window, hung UI, first close failure, safe force, exit confirmation, connected refusal, wrong lifetime/owner, superseded generation, Stop before/during grace, connection recovered during grace, fixture cleanup.
- suspended-identity: 10 PASS.
- login-recovery: 115 PASS (without optional additional Training assembly checks).
- recovery-settings: 7 PASS, synthetic profile only.
- Initial fixture test failed with unrealistic 100ms grace; production grace remained5000ms. Fixture now allows1500ms and asserts HWND readiness. Initial two harness calls omitted required path arguments and failed before executing tests; corrected invocations above pass. No product exception was hidden.
Evidence: artifacts/OwnedShutdown/{owned-shutdown,login-recovery,recovery-settings,suspended-identity}.log and build.log/probe-build.log.

## Actual ExpBase LIVE test (local UTC+03)
Only disconnected old test bot20244 was closed normally before replacing Core/General in the inactive test candidate. Rollback binary copies retained. Updated bot17244 started13:50:51, owned client2872 started13:51:04; automated login reachedReady13:51:30. Visual confirmation: ExpBase50, JanganX6437Y1025, HP5984/5984 MP1911/1911, no Training started.

The native game Exit command was used once to produce actual socket disconnect; no server/service/network policy changed. No manual dismissal of the resulting Disconnect popup during recovery.

| Time | Evidence |
| --- | --- |
|13:52:34|Disconnect Detected currentAgentSocket; Ready cleared|
|13:52:44|Client Closing pid2872 CloseMainWindow after configured10s retry|
|13:52:49|Grace expired; TerminateOwnedAfterCloseTimeout; gracefulRequest=True|
|13:52:49|Process Exited pid2872 confirmed=true|
|13:52:49|Client Restarting generation3 previousExitConfirmed=true|
|13:52:50|new owned client5044 created by bot17244|
|13:53:09|generation3 Ready; normal existing Automated Login completed|

Actual sequence: Disconnect Detected -> Client Closing -> Process Exited -> Client Restarting -> Ready. Old2872 absent; one replacement only. Recovered ExpBase visually confirmed inside same city. TheOnly bot19360/client23360 retained their original06:15:20/06:15:37 start times; no input or shutdown sent to them. Four private ExpBase .rs files SHA256-identical before/after (settings-check.json); no saved settings were changed by this fix.

Previous live Stop evidence also retained:13:05:40 phaseStopped generation7 retryTick0, and no launch after the canceled600s test deadline; retry10 restored afterward. New close-grace Stop protection tested Offline. No new live Stop-disconnect cycle needed.

## Limits and delivery
A complete production-server outage was not induced; repeated unavailable-server retries/backoff and Stop are covered by the existing policy's Offline tests, not claimed as new live outage validation. Graceful/hung process cases are actual benign Windows process tests, not actual game hangs. No packet/authentication changes, no combat/movement test in this task.

Updated test installation: artifacts/PersistentRecovery/Candidate (FunSRO Bot.exe), with Core and Data/Plugins/FunSro.General.dll from artifacts/OwnedShutdown/Build. Previous binary pair and manifest: artifacts/OwnedShutdown/Rollback. Source snapshot and manifest refreshed separately after documentation. Previous dist beta1/beta2/beta3 archives preserved. Do not copy over an active installation. No new version/ZIP or Stable declaration solely for this validation.
