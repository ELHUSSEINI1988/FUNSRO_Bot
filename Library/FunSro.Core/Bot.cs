using System;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Plugins;

namespace FunSro.Core;

public class Bot
{
    private readonly object _runGate = new();
    private Task _runTask;
    private bool _stopping;
    private long _stopRevision;
    private FunSro.Core.Network.Server _manualStopServer;
    private const int MaximumPatrolRecoveries = 2;
    private const long PatrolRecoveryCooldownMs = 60_000;
    private const long PatrolRecoveryBatchCooldownMs = 300_000;
    private int _patrolRecoveries;
    private long _lastPatrolRecoveryTick;
    private WeakReference<FunSro.Core.Network.Server> _lastPatrolRecoveryServer;
    private volatile bool _trainingActionsAllowed;
    private int _trainingAdmissionPublished;
    private int _desiredTraining;
    public bool DesiredTraining => Volatile.Read(ref _desiredTraining) != 0;

    private sealed class TownReturnRequest
    {
        public string Reason;
        public FunSro.Core.Network.Server Server;
        public CancellationTokenSource Run;
        public long Revision;
    }

    private TownReturnRequest _townReturnRequest;

    public bool RequestTownReturn(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return false;
        lock (_runGate)
        {
            if (!Running || _stopping || TokenSource == null) return false;
            var server = Kernel.Proxy?.Server;
            if (server == null || !ReferenceEquals(Kernel.Bot, this)) return false;
            if (_townReturnRequest != null
                && ReferenceEquals(_townReturnRequest.Run, TokenSource)
                && ReferenceEquals(_townReturnRequest.Server, server)
                && _townReturnRequest.Revision == _stopRevision)
                return false;
            _townReturnRequest = new TownReturnRequest
            {
                Reason = reason,
                Server = server,
                Run = TokenSource,
                Revision = _stopRevision
            };
            return true;
        }
    }

    public bool HasTownReturnRequest(FunSro.Core.Network.Server server, CancellationTokenSource run, long revision)
    {
        lock (_runGate)
        {
            var request = _townReturnRequest;
            return request != null
                && ReferenceEquals(request.Server, server)
                && ReferenceEquals(request.Run, run)
                && request.Revision == revision
                && ReferenceEquals(request.Run, TokenSource)
                && request.Revision == _stopRevision
                && Running && !_stopping;
        }
    }

    public string GetTownReturnReason(FunSro.Core.Network.Server server, CancellationTokenSource run, long revision)
    {
        lock (_runGate)
        {
            var request = _townReturnRequest;
            if (request == null
                || !ReferenceEquals(request.Server, server)
                || !ReferenceEquals(request.Run, run)
                || request.Revision != revision
                || !ReferenceEquals(request.Run, TokenSource)
                || request.Revision != _stopRevision
                || !Running || _stopping)
                return null;
            return request.Reason;
        }
    }

    public void ClearTownReturnRequest(CancellationTokenSource run, long revision)
    {
        lock (_runGate)
        {
            if (_townReturnRequest != null
                && ReferenceEquals(_townReturnRequest.Run, run)
                && _townReturnRequest.Revision == revision)
                _townReturnRequest = null;
        }
    }

    public bool TrainingActionsAllowed => Running &&
        (Botbase?.Name != "FunSro.Training" || _trainingActionsAllowed);

    public void SetTrainingActionsAllowed(bool allowed)
    {
        _trainingActionsAllowed = allowed;
        if (allowed && Running && Interlocked.Exchange(ref _trainingAdmissionPublished, 1) == 0)
            EventManager.FireEvent("OnTrainingActionsReady");
    }
    private static int _patrolRecoveryPending;
    public static event Func<FunSro.Core.Network.Server, bool> PatrolRecoveryRequested;
    public static bool PatrolRecoveryPending => Volatile.Read(ref _patrolRecoveryPending) != 0;

    public static void SetPatrolRecoveryPending(bool pending)
    {
        var value = pending ? 1 : 0;
        if (Interlocked.Exchange(ref _patrolRecoveryPending, value) != value)
            EventManager.FireEvent("OnPatrolRecoveryChanged");
    }

    public bool TryRecoverPatrol(CancellationTokenSource run, FunSro.Core.Network.Server server)
    {
        lock (_runGate)
        {
            var now = Environment.TickCount64;
            var elapsed = now - _lastPatrolRecoveryTick;
            if (_patrolRecoveries >= MaximumPatrolRecoveries && elapsed >= PatrolRecoveryBatchCooldownMs)
                _patrolRecoveries = 0;
            var reason = !Running || _stopping ? "TrainingNotRunning"
                : run?.IsCancellationRequested != false || !ReferenceEquals(run, TokenSource) ? "TrainingRunNotCurrent"
                : !MayResume(server, _stopRevision) ? "SessionNotCurrentOrManuallyStopped"
                : _patrolRecoveries >= MaximumPatrolRecoveries ? "PatrolRecoveryBudgetExhausted"
                : _lastPatrolRecoveryServer?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, server)
                    ? "RecoveryAlreadyUsedOnConnection"
                : _patrolRecoveries != 0 && elapsed < PatrolRecoveryCooldownMs ? "PatrolRecoveryCooldown"
                : null;
            if (reason != null)
            {
                Log.Notify($"[Recovery] Patrol denied; reason={reason}; used={_patrolRecoveries}/{MaximumPatrolRecoveries}; elapsedMs={elapsed}; cooldownMs={PatrolRecoveryCooldownMs}.");
                return false;
            }
            var request = PatrolRecoveryRequested;
            if (request == null)
            {
                Log.Notify("[Recovery] Patrol denied; reason=RecoveryHandlerMissing.");
                return false;
            }
            if (!request(server)) return false;
            _patrolRecoveries++;
            _lastPatrolRecoveryServer = new(server);
            _lastPatrolRecoveryTick = now;
            return true;
        }
    }

    public long PatrolRecoveryRetryAt(CancellationTokenSource run, FunSro.Core.Network.Server server)
    {
        lock (_runGate)
        {
            if (!Running || _stopping || run?.IsCancellationRequested != false
                || !ReferenceEquals(run, TokenSource) || !MayResume(server, _stopRevision)
                || _lastPatrolRecoveryServer?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, server))
                return 0;
            var delay = _patrolRecoveries >= MaximumPatrolRecoveries ? PatrolRecoveryBatchCooldownMs
                : _patrolRecoveries != 0 ? PatrolRecoveryCooldownMs : 0;
            var deadline = _lastPatrolRecoveryTick + delay;
            return delay != 0 && deadline > Environment.TickCount64 ? deadline : 0;
        }
    }

    public long StopRevision => Interlocked.Read(ref _stopRevision);

    public bool MayResume(FunSro.Core.Network.Server server, long revision)
    {
        lock (_runGate)
            return ReferenceEquals(Kernel.Bot, this) && server != null && ReferenceEquals(Kernel.Proxy?.Server, server)
                && !ReferenceEquals(_manualStopServer, server) && revision == _stopRevision;
    }

    public void StartIfUnchanged(FunSro.Core.Network.Server server, long revision)
    {
        if (FunSro.Core.Network.Proxy.MovementComparisonEnabled)
        {
            Log.Notify("[MoveCompare] Auto Start deferred for the controlled movement comparison.");
            return;
        }
        lock (_runGate)
        {
            if (MayResume(server, revision))
                Start();
        }
    }

    public void StopByUser() => StopByUser(TokenSource);

    public void ApplyTrainingButton(bool stop, CancellationTokenSource presentedRun, long presentedRevision)
    {
        if (stop)
        {
            StopByUser(presentedRun);
            return;
        }
        lock (_runGate)
        {
            if (presentedRevision != _stopRevision || !ReferenceEquals(presentedRun, TokenSource)) return;
            Start();
            if (Running && !ReferenceEquals(presentedRun, TokenSource))
            {
                _manualStopServer = null;
                _patrolRecoveries = 0;
                _lastPatrolRecoveryServer = null;
            }
        }
    }

    private void StopByUser(CancellationTokenSource expectedRun)
    {
        CancellationTokenSource run;
        lock (_runGate)
        {
            if (!ReferenceEquals(expectedRun, TokenSource)) return;
            _manualStopServer = Kernel.Proxy?.Server;
            Volatile.Write(ref _desiredTraining, 0);
            Interlocked.Increment(ref _stopRevision);
            run = TokenSource;
        }
        EventManager.FireEvent("OnManualTrainingStop");
        StopRun(run);
    }
    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="Bot" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public volatile bool Running;

    /// <summary>
    ///     Gets or sets to the <see cref="CancellationToken" />
    /// </summary>
    public CancellationTokenSource TokenSource;

    /// <summary>
    ///     Gets the base.
    /// </summary>
    /// <value>
    ///     The base.
    /// </value>
    public IBotbase Botbase { get; private set; }

    /// <summary>
    ///     Sets the botbase.
    /// </summary>
    /// <param name="botBase">The bot base.</param>
    public void SetBotbase(IBotbase botBase)
    {
        Botbase = botBase;
        Botbase.Initialize();

        EventManager.FireEvent("OnSetBotbase", botBase);
    }

    /// <summary>
    ///     Starts this instance.
    /// </summary>
    public void Start()
    {
        if (Kernel.OfflineMode)
        {
            Log.Warn("[FunSRO] Bot start blocked: OFFLINE mode.");
            return;
        }
        lock (_runGate)
        {
        if (!Game.Ready || Running || _stopping || Botbase == null || _runTask?.IsCompleted == false) return;
        TokenSource?.Dispose();
        var source = new CancellationTokenSource();
        _trainingActionsAllowed = false;
        _trainingAdmissionPublished = 0;
        _townReturnRequest = null;
        TokenSource = source;
        Volatile.Write(ref _desiredTraining, 1);
        Running = true; // Claim before queuing, preventing simultaneous Start calls.
        var caller = new System.Diagnostics.StackTrace(false).GetFrame(1)?.GetMethod();
        Log.Notify("[Bot.Start] source=" + caller?.DeclaringType?.FullName + "." + caller?.Name + "; tick=" + Environment.TickCount64);
        _runTask = Task.Run(async () =>
        {
            try
            {
                if (source.IsCancellationRequested) return;
                EventManager.FireEvent("OnStartBot");
                Botbase.Start();
                while (!source.IsCancellationRequested)
                {
                    if (Game.Ready) Botbase.Tick();
                    await Task.Delay(100, source.Token); // No disconnected busy spin; never reads a later run's token.
                }
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested) { }
            catch (Exception ex) { Log.Warn("[Training] Worker stopped: " + ex.GetType().Name); Stop(); }
            finally { lock (_runGate) { if (ReferenceEquals(TokenSource, source)) Running = false; } }
        });
        }
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public void Stop() => StopCore(null);

    public void StopRun(CancellationTokenSource expectedRun)
    {
        if (expectedRun != null)
            StopCore(expectedRun);
    }

    private void StopCore(CancellationTokenSource expectedRun)
    {
        bool wasRunning;
        lock (_runGate)
        {
            if (_stopping || (expectedRun != null && (!Running || !ReferenceEquals(TokenSource, expectedRun)))) return;
            _stopping = true;
            wasRunning = Running;
            Running = false;
            if (wasRunning) Interlocked.Increment(ref _stopRevision);
            if (_townReturnRequest != null && (expectedRun == null || ReferenceEquals(_townReturnRequest.Run, expectedRun) || ReferenceEquals(_townReturnRequest.Run, TokenSource)))
                _townReturnRequest = null;
            TokenSource?.Cancel();
        }
        var caller = new System.Diagnostics.StackTrace(false).GetFrame(2)?.GetMethod();
        Log.Notify("[Bot.Stop] source=" + caller?.DeclaringType?.FullName + "." + caller?.Name + "; running=" + wasRunning);
        try
        {
        ScriptManager.Stop();
        ShoppingManager.Stop();
        PickupManager.Stop();

        if (Botbase == null)
            return;

        if (!wasRunning)
            return;

        EventManager.FireEvent("OnStopBot");
        Log.Notify($"Stopping bot {Botbase.Title}");

        Game.SelectedEntity = null;
        Botbase.Stop();
        Running = false;

        Log.Notify($"Stoped bot {Botbase.Title}");
        Log.Status("Bot stopped");
        }
        finally { lock (_runGate) _stopping = false; }
    }
}
