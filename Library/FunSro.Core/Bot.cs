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
    private bool _patrolRecoveryUsed;
    private volatile bool _trainingActionsAllowed;
    private int _trainingAdmissionPublished;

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
            if (_patrolRecoveryUsed || !Running || _stopping || run?.IsCancellationRequested != false
                || !ReferenceEquals(run, TokenSource) || !MayResume(server, _stopRevision))
                return false;
            if (PatrolRecoveryRequested?.Invoke(server) != true) return false;
            _patrolRecoveryUsed = true;
            return true;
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
                _patrolRecoveryUsed = false;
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
        TokenSource = source;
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
