using System;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Network;

namespace FunSro.General.Components;

internal static class LoginRecovery
{
    internal static readonly LoginRecoveryPolicy Policy = new();
    private static CancellationTokenSource _cancellation = new();
    private static readonly object _taskGate = new();
    private static System.Threading.Timer _timer;
    private static Func<Task<bool>> _start;
    private static int _ticking;
    private static string _profile;
    private static string _account;
    private static long _enteredGeneration = -1;
    private static string _lastStatus;
    internal static bool PreparingClient;
    internal static bool AutoResumeAllowed;
    internal static CancellationToken Token { get { lock (_taskGate) return _cancellation.Token; } }
    internal static long Generation => Policy.Generation;

    internal static LoginRecoveryOptions ReadOptions() => new(
        GlobalConfig.Get("FunSRO.Login.AutoReconnect", false) && !Kernel.OfflineMode && !Kernel.SingleLoginAttempt,
        GlobalConfig.Get("FunSRO.Login.PhaseTimeoutSeconds", 60),
        GlobalConfig.Get("FunSro.General.EnableWaitAfterDC", false)
            ? Math.Clamp(GlobalConfig.Get("FunSro.General.WaitAfterDC", 3), 1, 10) * 60
            : GlobalConfig.Get("FunSRO.Login.RetryDelaySeconds", 10),
        GlobalConfig.Get("FunSRO.Login.MaximumAttempts", 5),
        GlobalConfig.Get("FunSRO.Login.RestartOwnedClient", false),
        GlobalConfig.Get("FunSRO.Login.AllowForceClose", false))
        { KeepReconnecting = GlobalConfig.Get("FunSRO.Login.KeepReconnecting", false) };

    internal static void Configure(Func<Task<bool>> start)
    {
        _start = start;
        if (_timer != null) return;
        Bot.PatrolRecoveryRequested += RequestPatrolRecovery;
        EventManager.SubscribeEvent("OnManualTrainingStop", () => { if (Policy.RecoveringPatrol) Stop(); });
        EventManager.SubscribeEvent("OnProfileChanged", Stop);
        EventManager.SubscribeEvent("OnGatewayServerConntected", () => Advance(LoginStage.ConnectingGateway));
        EventManager.SubscribeEvent("OnAgentServerConnected", () => Advance(LoginStage.ConnectingAgent));
        EventManager.SubscribeEvent("OnLoadCharacter", () => Advance(LoginStage.WaitingForReady));
        EventManager.SubscribeEvent("OnStartBot", () => { if (Game.Ready) AutoResumeAllowed = GlobalConfig.Get("FunSro.General.StartBot", false); });
        EventManager.SubscribeEvent("OnStopBot", () => { if (!PreparingClient) AutoResumeAllowed = false; });
        _timer = new System.Threading.Timer(_ => Tick(), null, 1000, 1000);
    }

    private static bool RequestPatrolRecovery(Server server)
    {
        var proxy = Kernel.Proxy;
        var options = ReadOptions();
        if (!Game.Ready || Game.Clientless || proxy?.IsConnectedToAgentserver != true
            || !ReferenceEquals(proxy.Server, server) || !server.IsConnected || server.IsClosing
            || !ClientManager.IsRunning || ClientManager.OwnedIdentity == null || ClientManager.StartInProgress
            || !AutoResumeAllowed || !options.Enabled || !options.RestartClient
            || !GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin")
            || GlobalConfig.Get<bool>("FunSro.General.UseReturnScroll")
            || !Current(Generation) || !Policy.TryBeginPatrolRecovery(Generation, Environment.TickCount64))
            return false;
        Log.Notify("[Recovery] Unsettled Patrol. Closing the current transport for bounded owned-client recovery.");
        Publish();
        server.Disconnect();
        return true;
    }

    internal static long Begin()
    {
        CancelTasks();
        _profile = ProfileManager.SelectedProfile;
        _account = GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername");
        AutoResumeAllowed = GlobalConfig.Get("FunSro.General.StartBot", false);
        _enteredGeneration = -1;
        var generation = Policy.Begin(ReadOptions(), Environment.TickCount64);
        Publish(); return generation;
    }

    internal static bool Current(long generation) => generation == Policy.Generation && Policy.Active
        && string.Equals(_profile, ProfileManager.SelectedProfile, StringComparison.Ordinal)
        && string.Equals(_account, GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername"), StringComparison.Ordinal);

    private static void CancelTasks()
    {
        CancellationTokenSource previous;
        lock (_taskGate) { previous = _cancellation; _cancellation = new CancellationTokenSource(); }
        previous.Cancel(); previous.Dispose();
        AutoLogin.CancelPending();
    }

    internal static void Stop()
    {
        Policy.Stop(); AutoResumeAllowed = false; CancelTasks(); Publish();
    }

    internal static void Advance(LoginStage stage)
    {
        if (Current(Generation)) Policy.Advance(Generation, stage, Environment.TickCount64);
        Publish();
    }

    internal static void Fail(LoginFailure failure)
    {
        if (Current(Generation) && Policy.Fail(Generation, failure, Environment.TickCount64))
        { AutoLogin.CancelPending(); Publish(); }
    }

    internal static bool ClaimCharacter()
    {
        var generation = Generation;
        if (!Current(generation) || Interlocked.Exchange(ref _enteredGeneration, generation) == generation) return false;
        Advance(LoginStage.SelectingCharacter); return true;
    }

    internal static string DisplayStatus => Policy.Stage==LoginStage.Ready
        ? LanguageManager.GetLangBySpecificKey("FunSro.General", "LoginStage.Ready", "Connected - Ready")
        : LanguageManager.GetLangBySpecificKey("FunSro.General", "LoginStage." + Policy.Stage, Policy.Stage.ToString())
        + $" [{Policy.Attempt}/{Policy.Options.MaximumAttempts}]"
        + (Policy.Failure.HasValue ? " — " + LanguageManager.GetLangBySpecificKey("FunSro.General", "LoginFailure." + Policy.Failure, Policy.Failure.ToString()) : "")
        + (Policy.Stage == LoginStage.Retrying ? $" ({Math.Max(0, (Policy.NextRetry - Environment.TickCount64 + 999) / 1000)}s)" : "");

    internal static void Publish(bool force = false)
    {
        Bot.SetPatrolRecoveryPending(Policy.Active && Policy.RecoveringPatrol);
        if (Policy.Stage == LoginStage.Idle) return;
        var text = DisplayStatus;
        if (!force && text == _lastStatus) return;
        _lastStatus = text; Log.Status(text);
        Log.Notify($"[Login] generation={Policy.Generation}; phase={Policy.Stage}; attempt={Policy.Attempt}; failure={Policy.Failure}; failurePhase={Policy.FailedStage}; retryTick={Policy.NextRetry}");
    }

    private static async void Tick()
    {
        if (Interlocked.CompareExchange(ref _ticking, 1, 0) != 0) return;
        try
        {
            if (Game.Ready) { Policy.CheckTimeout(Environment.TickCount64, true); Publish(); return; }
            if (!Policy.Active) return;
            if (!Current(Generation)) { Stop(); return; }
            Policy.CheckTimeout(Environment.TickCount64, Game.Ready);
            Publish();
            // Let the owned startup operation release its gate before claiming
            // recovery; a slow startup is not unsafe ownership or a manual stop.
            if (ClientManager.StartInProgress) return;
            if (!Policy.TryClaimRecovery(Environment.TickCount64, Game.Ready, out var generation)) return;
            AutoLogin.CancelPending();
            if (Kernel.OfflineMode || Kernel.SingleLoginAttempt || Game.Ready || !Current(generation)) { Stop(); return; }
            var token = Token;
            var disconnectedProxy = Kernel.Proxy;
            // A timed-out login can still own a connected socket. Abort only
            // that failed generation before closing its verified owned client.
            if (Policy.CanResetFailedClient(generation, Game.Ready) && Current(generation)
                && disconnectedProxy?.Server?.IsConnected == true)
            {
                Log.Notify($"[Recovery] Aborting failed login transport; generation={generation}; failure={Policy.Failure}");
                if (!Current(generation) || Game.Ready || token.IsCancellationRequested) return;
                disconnectedProxy.Server.Disconnect();
                var disconnectDeadline=Environment.TickCount64+2000;
                while(Current(generation)&&!Game.Ready&&disconnectedProxy.Server?.IsConnected==true&&Environment.TickCount64<disconnectDeadline)
                    await Task.Delay(20,token);
            }
            bool ConfirmedDisconnect() => Current(generation) && !Game.Ready
                && ReferenceEquals(disconnectedProxy, Kernel.Proxy)
                && disconnectedProxy != null && !disconnectedProxy.IsConnectedToAgentserver && !disconnectedProxy.IsConnectedToGatewayserver
                && disconnectedProxy.Server?.IsConnected != true
                && Policy.CanResetFailedClient(generation, Game.Ready);
            if (ClientManager.IsRunning)
            {
                if (!Policy.Options.RestartClient || !await ClientManager.CloseOwnedForRecovery(ClientManager.OwnedIdentity, Policy.Options.ForceClose, token, () => Current(generation) && !Game.Ready, ConfirmedDisconnect))
                { if (Current(generation)) { Policy.Stop(true, LoginFailure.UnsafeClientOwnership); Publish(); } return; }
            }
            if (Game.Ready || !Current(generation) || token.IsCancellationRequested) return;
            if (!Policy.RestartAfterRecovery(generation, Environment.TickCount64)) return;
            CancelTasks(); Publish();
            if (Game.Clientless) { Game.Start(); Advance(LoginStage.ConnectingGateway); return; }
            if (Game.ClientType is GameClientType.RuSro or GameClientType.Japanese)
            { Policy.Stop(true); Publish(); return; } // Regional external authentication still requires its normal UI flow.
            Log.Notify($"[Recovery] Client Restarting generation={Policy.Generation}; previousExitConfirmed=true");
            if (_start == null || !await _start()) Fail(LoginFailure.ClientStartupFailure);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        { Log.Warn("[Login] Recovery stopped: " + ex.GetType().Name); Policy.Stop(true); Publish(); }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }
}
