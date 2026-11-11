using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Network;

namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Handles the "return to training area" loop: town script, reverse scroll, walkback script or auto-routing.
/// </summary>
internal class LoopBundle : IBundle
{
    private const int ReverseInventorySyncTimeout = 10000;
    private const int ReverseUseRetryInterval = 750;
    private const int ReverseMallCooldown = 5000;
    private const int MaxAutoRouteAttempts = 3;

    private bool _townScriptCompleted;
    private bool _startedFromTown;
    private bool _waitingForTownSkipDelay;
    private int _townSkipDelayStartedAt;
    private int _townSkipDelay;

    private bool _reverseAttempted;
    private readonly ReverseReturnPolicy _reverseProgress = new();
    private long _teleportSerial;
    private uint _reverseItemId;
    private int _reverseCountBefore;
    private bool _reverseUnknownLogged;
    private bool _waitingForReverseTeleport;
    private int _reverseInventorySyncStartedAt;
    private int _nextReverseUseAttemptAt;
    private bool _reverseInventorySyncWaitLogged;
    private bool _reverseMallWaitLogged;
    private bool _waitingForOtherItemUse;
    private long _otherItemUseDeadline;

    /// <summary>
    ///     Set when the player died during the current session so the reverse scroll is used
    ///     even when the town has no recorded town script.
    /// </summary>
    private bool _returnFromDeath;

    private bool _returnBlocked;
    private bool _returnWarningShown;
    private string _returnReason;
    private long _distanceReturnBaseline;

    private bool _autoRouteRetryPending;
    private bool _waitingForRouteAction;
    private long _routePreparationDeadline;
    private int _autoRouteAttempts;
    private WaypointPositions.Sample _autoRouteRecoverySource;
    private Player _autoRouteRecoveryPlayer;
    private ScriptManager.CorrectedWalk _correctedWalk;
    private CancellationTokenSource _recoveryRun;
    private readonly HashSet<string> _failedLocalSegments = new();

    public LoopConfig Config { get; private set; }

    public bool Running { get; private set; }

    public bool TownscriptRunning { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether training should be suppressed while the loop is handling a return.
    /// </summary>
    public bool SuppressTraining =>
        Running
        || _waitingForTownSkipDelay
        || _waitingForReverseTeleport
        || _returnBlocked
        || _autoRouteRetryPending
        || _reverseInventorySyncStartedAt != 0
        || _waitingForOtherItemUse
        || _reverseProgress.Pending
        || WorldNavigationExecutor.TransitionUnresolved(Kernel.Proxy?.Server,Interlocked.Read(ref _teleportSerial));

    public void Invoke()
    {
        if (!Running)
            return;

        if (Config.UseSpeedDrug && !TownscriptRunning)
        {
            if (!Game.Player.State.ActiveBuffs.Any(skill => skill.Record.Params.Contains(1752396901)))
            {
                var item = Game.Player.Inventory.GetItem(
                    new TypeIdFilter(3, 3, 13, 1),
                    candidate => candidate.Record.Desc1.Contains("_SPEED_")
                );

                item?.Use();
            }
        }

        if (Config.UseVehicle && !Game.Player.HasActiveVehicle && !Game.Player.IsInDungeon)
        {
            Game.Player.SummonVehicle();

            //Wait for the vehicle to spawn
            Thread.Sleep(1000);
        }

        //We don't need to use buffs in town...
        if (Config.CastBuffs && !TownscriptRunning)
            Bundles.Buff.Invoke();
    }

    public void Refresh()
    {
        var reverseSelection = PlayerConfig.Get<int>("FunSro.Training.comboReverseDestination", 0);

        Config = new LoopConfig
        {
            WalkScript = PlayerConfig.Get<string>("FunSro.Walkback.File", null),
            UseSpeedDrug = PlayerConfig.Get<bool>("FunSro.Training.checkUseSpeedDrug", false),
            UseVehicle = PlayerConfig.Get<bool>("FunSro.Training.checkUseMount", true),
            CastBuffs = PlayerConfig.Get<bool>("FunSro.Training.checkCastBuffs", true),
            UseReverse = PlayerConfig.Get<bool>("FunSro.Training.checkBoxUseReverse", false),
            SkipTownNpcs = PlayerConfig.Get<bool>("FunSro.Training.checkSkipTownNpcs", false),
            UseAutoRoute = PlayerConfig.Get<bool>("FunSro.Training.checkAutoRoute", false),
            ReverseDestination =
                reverseSelection == 1
                    ? ReverseDestination.LastRecallPosition
                    : ReverseDestination.LastDeathPosition,
        };

        if (_returnBlocked && !_reverseProgress.Pending && (Config.UseReverse || HasWalkbackScript() || Config.UseAutoRoute))
        {
            _returnBlocked = false;
            _returnWarningShown = false;
        }
    }

    public void Stop()
    {
        if (ScriptManager.Running)
            ScriptManager.Stop();

        if (ShoppingManager.Running)
            ShoppingManager.Stop();

        Running = false;
        TownscriptRunning = false;
        ResetReturnState();
    }

    public void Start(string reason = null)
    {
        if (Kernel.Bot?.Running != true) return;
        if (
            !Game.Ready
            || Game.Player.Teleportation != null
            || Game.Player.State.LifeState == LifeState.Dead
            || Game.Player.Exchanging
            || Game.Player.State.ScrollState == ScrollState.NormalScroll
            || Game.Player.State.ScrollState == ScrollState.ThiefScroll
        )
            return;

        if (Running)
            return;
        if (IsInTownRegion()) RecordReturnReason("TownDeparture");
        else if (_returnFromDeath) RecordReturnReason("DeathRecovery");
        else if (reason != null && _returnReason == null) RecordReturnReason(reason);
        if (ObservePendingReverse()) return;
        if (WaitForOtherItemUse() || _returnBlocked) return;
        if (_returnReason == "OutsideTrainingRadius" && _autoRouteAttempts == 0 && _autoRouteRetryPending)
        {
            var player = Game.Player;
            var proxy = Kernel.Proxy;
            var stopped = WaypointPositions.Read(player, proxy);
            var stationary = stopped?.Sequence > _distanceReturnBaseline && !ScriptManager.Running
                && !player.InAction && !PacketManager.HasPendingAction(proxy?.Server)
                && player.State.ScrollState == ScrollState.Cancel
                && WaypointPositions.CanRecover(stopped, proxy, Environment.TickCount64, Game.Ready,
                    !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy));
            if (TryCancelSettledDistanceReturn(stopped, stationary)) return;
        }

        _autoRouteRetryPending = false;
        Running = true;

        try
        {
            Refresh();

            if (_autoRouteRecoverySource != null)
            {
                RunAutoRoute();
                return;
            }

            if (Game.Player.Untouchable)
            {
                if (Config.SkipTownNpcs && Config.UseReverse)
                    CheckForTownScript();

                return;
            }

            CheckForTownScript();
        }
        finally
        {
            Running = false;
        }
    }

    private void RecordReturnReason(string reason)
    {
        if (_returnReason == reason) return;
        _returnReason = reason;
        if (reason == "OutsideTrainingRadius")
        {
            var proxy = Kernel.Proxy;
            _distanceReturnBaseline = Math.Max(WaypointPositions.Read(Game.Player, proxy)?.Sequence ?? 0,
                WaypointPositions.ReadDestination(Game.Player, proxy)?.Sequence ?? 0);
        }
        var area = Kernel.Bot.Botbase.Area;
        Log.Notify($"[Return] reason={reason}; distance={area.Position.DistanceToPlayer():0.0}; radius={area.Radius}.");
    }

    /// <summary>
    ///     Called when the player died. The bot will use the reverse scroll as soon as the
    ///     character is resurrected, even if the town has no recorded town script.
    /// </summary>
    public void OnPlayerDied()
    {
        if (!Kernel.Bot.Running)
            return;

        ResetReturnState();
        _returnFromDeath = true;
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.4af857ebce", "[Return] Character died; reverse scroll after resurrection."));
    }

    /// <summary>
    ///     Called when an in-game teleport completed.
    /// </summary>
    public void OnTeleportComplete()
    {
        Interlocked.Increment(ref _teleportSerial);
        ObservePendingReverse(); // Reconcile even after Stop; never starts Training itself.
    }

    /// <summary>
    ///     Called every tick while the character is inside the training area. Clears a stale
    ///     return state (for example when the reverse scroll landed us next to the area).
    /// </summary>
    public void MarkTrainingAreaReached()
    {
        if (_reverseProgress.Pending) return;
        if (
            !_returnFromDeath
            && !_townScriptCompleted
            && !_startedFromTown
            && !_reverseAttempted
            && !_waitingForReverseTeleport
            && !_returnBlocked
            && !_autoRouteRetryPending
            && !_waitingForTownSkipDelay
        )
            return;

        ResetReturnState();
    }

    /// <summary>
    ///     Checks for the town script of the current region.
    /// </summary>
    public void CheckForTownScript()
    {
        if (ScriptManager.Running || ObservePendingReverse())
            return;

        if (!_townScriptCompleted)
        {
            var townScript = Path.Combine(
                ScriptManager.InitialDirectory,
                "Towns",
                Game.Player.Movement.Source.Region + ".rbs"
            );

            if (File.Exists(townScript))
            {
                if (PlayerConfig.Get<bool>("FunSro.Protection.checkStopBotOnReturnToTown", false))
                {
                    Kernel.Bot.Stop();
                    return;
                }

                _startedFromTown = true;

                if (Config.SkipTownNpcs)
                {
                    if (!_waitingForTownSkipDelay)
                    {
                        _waitingForTownSkipDelay = true;
                        _townSkipDelayStartedAt = Kernel.TickCount;
                        _townSkipDelay = Random.Shared.Next(1000, 2001);

                        Log.Notify(
                            FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.66a651d2d8", "[Return] Skipping town NPCs; wait {0:0.0} seconds before scroll.", (double)_townSkipDelay / 1000)
                        );
                        return;
                    }

                    if (Kernel.TickCount - _townSkipDelayStartedAt < _townSkipDelay)
                        return;

                    _waitingForTownSkipDelay = false;
                }
                else
                {
                    Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.8c3bc90f94", "Loading town script..."));
                    TownscriptRunning = true;
                    ScriptManager.Load(townScript);
                    ScriptManager.RunScript(false, false);
                    TownscriptRunning = false;

                    if (!ScriptManager.LastRunSucceeded) { BlockReturnToTraining("[Return] Town script failed or was cancelled."); return; }

                    if (!Kernel.Bot.Running)
                        return;
                }
            }

            _townScriptCompleted = true;
        }

        // The reverse scroll is the primary way back to the training area: it works even when
        // the town has no recorded script and when the NavMesh cannot connect town to field.
        var choice = ReverseReturnPolicy.Choose(Config.UseReverse, Config.UseAutoRoute, HasWalkbackScript(), _reverseProgress.Pending, _reverseAttempted);
        if (choice == ReturnRouteChoice.Reverse && TryUseReverseScroll())
            return;

        if (_waitingForReverseTeleport)
            return;

        CheckForWalkbackScript(_startedFromTown);
    }

    /// <summary>
    ///     Checks for the walkback script; falls back to auto-routing when enabled and no script exists.
    /// </summary>
    public void CheckForWalkbackScript(bool startFromTown = false)
    {
        if (ObservePendingReverse() || WaitForOtherItemUse()) return;
        if (Game.Player.Untouchable || ScriptManager.Running || !Kernel.Bot.Running)
            return;

        var routeChoice = ReverseReturnPolicy.Choose(false, Config.UseAutoRoute, HasWalkbackScript(), _reverseProgress.Pending, true);
        if (routeChoice == ReturnRouteChoice.Waiting) return;
        if (routeChoice == ReturnRouteChoice.AutomaticWalk) { RunAutoRoute(); return; }

        if (!HasWalkbackScript())
        {
            if (Config.UseAutoRoute)
            {
                RunAutoRoute();
                return;
            }

            BlockReturnToTraining(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.4d92dd149f", "No return route to training area."));
            return;
        }

        RunSelectedWalkScript();
    }

    private void RunSelectedWalkScript()
    {
        Log.NotifyLang("LoadingWalkScript", Config.WalkScript);

        ScriptManager.Load(Config.WalkScript);
        if (!WalkRoutePlan.TryValidate(ScriptManager.Commands, Game.Player.Position, out var points, out var routeError)
            || points[^1].DistanceTo(GetTrainingAreaPosition()) > Math.Max(1, Kernel.Bot.Botbase.Area.Radius))
        {
            BlockReturnToTraining("[Walk] Route preflight failed: " + (routeError ?? "EndpointOutsideTrainingArea") + "; no movement sent.");
            return;
        }
        Invoke();
        // Execute every recorded point in order; never jump to a nearby later line.
        var run = Kernel.Bot.TokenSource;
        ScriptManager.RunScript(false, false, true, Bundles.Movement.ObstacleRecovery.TryWalk);
        if (run?.IsCancellationRequested != false || !ReferenceEquals(run, Kernel.Bot.TokenSource)) return;
        if (!ScriptManager.LastRunSucceeded)
        {
            if (ScriptManager.LastCorrectedWalk != null) _autoRouteAttempts++;
            if (!TryQueueCorrectedWalk())
                BlockReturnToTraining("[Return] Walk script halted: " + (ScriptManager.LastMovementFailure ?? "CancelledOrUnknown") + ".");
            return;
        }

        if (WalkAreaReached())
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.6eed13ab6a", "[Return] Reached training area; resuming."));
            Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            ResetReturnState();
            return;
        }

        BlockReturnToTraining(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.a096ea96d1", "Route ended before training area."));
    }

    /// <summary>
    ///     Resets the loop state when a new training area is selected.
    /// </summary>
    public void PrepareForNewTrainingArea()
    {
        _townScriptCompleted = false;
        _startedFromTown = false;
        _returnBlocked = false;
        _returnWarningShown = false;
        ResetReturnState();
    }

    private bool HasWalkbackScript()
    {
        return !string.IsNullOrWhiteSpace(Config?.WalkScript) && File.Exists(Config.WalkScript);
    }

    private bool WalkAreaReached(bool requireStoppedEvidence = false)
    {
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var destination = GetTrainingAreaPosition();
        var radius = Math.Max(1, Kernel.Bot.Botbase.Area.Radius);
        if (!requireStoppedEvidence) return !player.Movement.Moving && destination.DistanceToPlayer() <= radius;
        var stopped = WaypointPositions.Read(player, proxy);
        return WaypointPositions.CanRecover(stopped, proxy, Environment.TickCount64, Game.Ready,
            !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy))
            && stopped.Position.Region.Id == destination.Region.Id && stopped.Position.DistanceTo(destination) <= radius;
    }

    private Position GetTrainingAreaPosition()
    {
        return Kernel.Bot?.Botbase?.Area.Position ?? Game.Player.Movement.Source;
    }

    private void RunAutoRoute()
    {
        if (WaitForOtherItemUse()) return;
        if(WorldNavigationExecutor.TransitionUnresolved(Kernel.Proxy?.Server,Interlocked.Read(ref _teleportSerial)))
        {BlockReturnToTraining("Earlier NPC teleport outcome unresolved; no movement/retry.");return;}
        var recoverySource = _autoRouteRecoverySource;
        var recoveryRun = _recoveryRun;
        var recoveringLocal = recoverySource != null;
        if (!recoveringLocal && !PrepareAutoRouteMovement())
            return;

        var source = Game.Player.Movement.Source;
        if (recoveringLocal)
        {
            if (!RecoverySourceCurrent(recoverySource))
            { BlockReturnToTraining("[Return] RecoverySourceChangedOrUnsettled; no movement sent."); return; }
            source = recoverySource.Position;
            Log.Notify("[AutoRoute] Planning from packet-confirmed stopped source, not interpolated entity position.");
        }
        var destination = GetTrainingAreaPosition();

        Log.Notify($"[AutoRoute] startRegion={source.Region.Id}; startLocal=({source.XOffset},{source.YOffset}); trainingRegion={destination.Region.Id}; trainingLocal=({destination.XOffset},{destination.YOffset}); radius={Kernel.Bot.Botbase.Area.Radius}");
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.b55cf2ecdc", "[Return] Calculating route from {0} to {1}...", source, destination));

        string routeFile = null;
        var planned = recoveringLocal
            ? AutoRoutePathfinder.TryBuildLocal(source, destination, out var route, out var error)
            : AutomaticRouteStore.TryPrepare(source, destination, out route, out routeFile, out error);
        if (!planned)
        {
            if (recoveringLocal)
            {
                var detour = recoveryRun != null && RecoverySourceCurrent(recoverySource)
                    && Bundles.Movement.ObstacleRecovery.TryWalk(destination, recoveryRun.Token) == true;
                if (recoveryRun?.IsCancellationRequested != false || !ReferenceEquals(recoveryRun, Kernel.Bot.TokenSource))
                    return;
                if (detour && WalkAreaReached(requireStoppedEvidence: true))
                {
                    Log.Notify("[Return] Training area confirmed after local detour.");
                    ResetReturnState();
                    return;
                }
                BlockReturnToTraining("[Return] NoSafeLocalRoute: " + error + "; Return remains required.");
                return;
            }
            if(WorldNavigationPlanner.TryPlan(source,destination,
                PlayerConfig.Get("FunSro.Training.checkAllowNpcTeleports",false),
                PlayerConfig.Get("FunSro.Training.NpcTeleportFeeBudget",0),out var world,out var worldError))
            {
                Log.Notify($"[WorldNav] Fully validated plan: stages={world.Steps.Count}; fee={world.Fee}; NavLinkSHA256={world.DataHash??"none"}");
                if(WorldNavigationExecutor.Execute(world,()=>Interlocked.Read(ref _teleportSerial),out worldError)&&WalkAreaReached())
                {Log.Notify("[WorldNav] Training area reached; resuming existing Training engine.");ResetReturnState();return;}
                BlockReturnToTraining("[Route] Native route execution failed: "+worldError+"; no fallback over an unresolved transition.");
                return;
            }
            if(HasWalkbackScript())
            {
                Log.Notify("[Route] Automatic route unavailable: "+(worldError??error)+"; validating selected walkscript instead.");
                RunSelectedWalkScript();
                return;
            }
            BlockReturnToTraining("[Route] Automatic route unavailable: "+(worldError??error)+"; no permitted fallback script.");
            return;
        }

        if (route.Count == 0)
        {
            BlockReturnToTraining(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.fd57dcf4be", "Automatic routing produced no valid waypoints."));
            return;
        }

        if (recoveringLocal && !RecoverySourceCurrent(recoverySource))
        {
            BlockReturnToTraining("[Return] RecoverySourceChangedDuringPreflight; no movement sent.");
            return;
        }
        _autoRouteRecoverySource = null;
        _correctedWalk = null;
        _autoRouteAttempts++;
        Log.Notify("[AutoRoute] Verified client NavMesh route: " + (routeFile ?? "local recovery"));
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.7805aa3a1a", "[Return] Route has {0} waypoints; starting movement.", route.Count));

        ScriptManager.Load(route.Select(AutoRoutePathfinder.ToMoveCommand).ToArray());
        var routePlayer = Game.Player;
        var routeSession = Kernel.Proxy;
        var routeConnection = routeSession?.Server;
        var routeRun = Kernel.Bot.TokenSource;
        var sourceSequence = WaypointPositions.Read(routePlayer, routeSession)?.Sequence ?? 0;
        ScriptManager.RunScript(false, false, true, Bundles.Movement.ObstacleRecovery.TryWalk, requireServerArrival: recoveringLocal);
        if (routeRun?.IsCancellationRequested != false || !ReferenceEquals(routeRun, Kernel.Bot.TokenSource)
            || !ReferenceEquals(routeSession, Kernel.Proxy) || !ReferenceEquals(routeConnection, Kernel.Proxy?.Server))
            return;
        if (!ScriptManager.LastRunSucceeded)
        {
            var failure = ScriptManager.LastMovementFailure;
            if (TryQueueCorrectedWalk()) return;
            var limit = Math.Clamp(PlayerConfig.Get("FunSro.Training.LocalRecoveryAttempts", 1), 0, 2);
            bool eligible = failure == "ActualSourceBlocked" || failure == "NoObservedServerProgress";
            var index = ScriptManager.CurrentLineIndex;
            bool Current() => routePlayer != null && ReferenceEquals(routePlayer, Game.Player)
                && ReferenceEquals(routeSession, Kernel.Proxy) && Kernel.Bot.Running && Game.Ready;
            bool ConfirmedStop(WaypointPositions.Sample sample) => Current()
                && WaypointPositions.CanRecover(sample, routeSession, Environment.TickCount64,
                    true, !routePlayer.Movement.Moving, WaypointPositions.ReadDestination(routePlayer, routeSession));
            var known = WaypointPositions.Read(routePlayer, routeSession);
            if (!Current()) return;
            bool confirmedStop = ConfirmedStop(known);
            if (eligible && index >= 0 && index < route.Count && _autoRouteAttempts <= limit && confirmedStop
                && (failure == "ActualSourceBlocked" || known.Sequence > sourceSequence)
                && known.Position.TryGetNavMeshTransform(out var actual)
                && route[index].TryGetNavMeshTransform(out var failed)
                && !FunSro.NavMeshApi.NavMeshManager.Raycast(new(actual), new(failed), FunSro.NavMeshApi.NavMeshRaycastType.Move, out var hit)
                && hit != null)
            {
                var segment = LocalSegment(known.Position, route[index]);
                if (_failedLocalSegments.Add(segment))
                {
                    _autoRouteRecoverySource = known; _autoRouteRecoveryPlayer = Game.Player;
                    _recoveryRun = routeRun;
                    _autoRouteRetryPending = true;
                    Log.Warn("[AutoRoute] Confirmed stopped source and native collision; excluding failed direct segment via existing Raycast; bounded local replan pending. " + segment);
                    return;
                }
            }
            BlockReturnToTraining("[Return] Walk halted: " + (failure ?? "CancelledOrUnknown") + "; no unconfirmed move retried."); return;
        }

        if (WalkAreaReached(recoveringLocal))
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.091b7e7874", "[Return] Reached training area by automatic route; resuming."));
            Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            ResetReturnState();
            return;
        }

        if (recoveringLocal || _autoRouteAttempts >= MaxAutoRouteAttempts)
        {
            BlockReturnToTraining("[Return] Training area arrival was not verified.");
            return;
        }

        _autoRouteRetryPending = true;
        Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.5abb5e3ac7", "[Return] Not there yet; recalculating ({0}/{1}).", _autoRouteAttempts, MaxAutoRouteAttempts));
    }

    internal static bool CanResumeCorrectedWalk(string failure, bool confirmedStop, long sequence, long baseline,
        int attempts, int limit)
        => failure == "ServerPositionCorrection" && confirmedStop && sequence > baseline
            && attempts > 0 && attempts <= limit;

    private bool TryQueueCorrectedWalk()
    {
        var correction = ScriptManager.LastCorrectedWalk;
        if (correction == null) return false;
        _autoRouteRecoveryPlayer = correction.Player;
        _recoveryRun = correction.Run;
        _correctedWalk = correction;
        var stationary = RecoverySourceCurrent(correction.Stopped);
        if (TryCancelSettledDistanceReturn(correction.Stopped, stationary)) return true;
        var limit = Math.Clamp(PlayerConfig.Get("FunSro.Training.LocalRecoveryAttempts", 1), 0, 2);
        if (!CanResumeCorrectedWalk(ScriptManager.LastMovementFailure, stationary,
            correction.Stopped.Sequence, correction.Accepted.Sequence, _autoRouteAttempts, limit)
            || !_failedLocalSegments.Add(LocalSegment(correction.Stopped.Position, correction.Accepted.Position)))
        {
            _correctedWalk = null;
            return false;
        }
        _autoRouteRecoverySource = correction.Stopped;
        _autoRouteRetryPending = true;
        Log.Notify("[Return] Confirmed stationary after correction; preflighting local walk.");
        return true;
    }

    private bool TryCancelSettledDistanceReturn(WaypointPositions.Sample stopped, bool stationary)
    {
        if (stopped == null || _returnReason != "OutsideTrainingRadius") return false;
        var independentReturn = _startedFromTown || _returnFromDeath || _waitingForTownSkipDelay
            || _reverseAttempted || _waitingForReverseTeleport || _reverseProgress.Pending
            || _reverseInventorySyncStartedAt != 0 || WorldNavigationExecutor.TransitionUnresolved(
                Kernel.Proxy?.Server, Interlocked.Read(ref _teleportSerial)) || IsInTownRegion();
        var area = Kernel.Bot.Botbase.Area;
        if (CanCancelDistanceReturn(_returnReason, independentReturn, stationary
            && stopped.Position.Region.Id == area.Position.Region.Id,
            stopped.Position.DistanceTo(area.Position), area.Radius))
        {
            Log.Notify("[Return] OutsideTrainingRadius resolved by a confirmed stationary position inside the saved radius.");
            ResetReturnState();
            return true;
        }
        return false;
    }

    internal static bool CanCancelDistanceReturn(string reason, bool independentReturn, bool stationary, double distance, int radius)
        => reason == "OutsideTrainingRadius" && !independentReturn && stationary && distance <= radius;

    private static string LocalSegment(Position source, Position destination)
        => FormattableString.Invariant($"{source.Region.Id}:{source.X:0.0},{source.Y:0.0}->{destination.Region.Id}:{destination.X:0.0},{destination.Y:0.0}");

    private bool RecoverySourceCurrent(WaypointPositions.Sample source)
    {
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var connection = proxy?.Server;
        var run = _recoveryRun;
        var correction = _correctedWalk;
        if (!Game.Ready || player == null || !ReferenceEquals(player, _autoRouteRecoveryPlayer)
            || connection?.IsConnected != true || Kernel.Bot?.Running != true
            || run?.IsCancellationRequested != false || !ReferenceEquals(run, Kernel.Bot.TokenSource)
            || player.Teleportation != null || player.State.ScrollState != ScrollState.Cancel
            || player.InAction || PacketManager.HasPendingAction(connection)
            || ItemUseEvidence.HasPending(connection) || WaypointPositions.Read(player, proxy)?.Sequence != source.Sequence)
            return false;
        var destination = WaypointPositions.ReadDestination(player, proxy);
        return correction == null
            ? WaypointPositions.CanRecover(source, proxy, Environment.TickCount64, true, !player.Movement.Moving, destination)
            : ReferenceEquals(correction.Connection, connection)
                && WaypointPositions.IsStoppedAfterMove(source, correction.Accepted, destination, proxy,
                    Environment.TickCount64, true, player.Movement.Moving);
    }

    private bool PrepareAutoRouteMovement()
    {
        if (_routePreparationDeadline != 0 && Environment.TickCount64 >= _routePreparationDeadline)
        {
            BlockReturnToTraining("[Return] Native movement/action did not settle in time; no new movement sent.");
            return false;
        }
        if (Game.Player.Movement.Moving)
        {
            if (_routePreparationDeadline == 0)
            {
                _routePreparationDeadline = Environment.TickCount64 + 15_000;
                Log.Warn("[Walk] AlreadyMoving; waiting for the active movement to settle.");
            }
            _autoRouteRetryPending = true;
            return false;
        }

        Invoke();

        if (!Game.Player.InAction && !PacketManager.HasPendingAction(Kernel.Proxy?.Server))
        {
            _waitingForRouteAction = false;
            _routePreparationDeadline = 0;
            return true;
        }

        _autoRouteRetryPending = true;
        if (_routePreparationDeadline == 0) _routePreparationDeadline = Environment.TickCount64 + 15_000;

        if (!_waitingForRouteAction)
        {
            _waitingForRouteAction = true;
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.d5261e65a5", "[Return] Completing buffs before moving."));
        }

        return false;
    }

    private bool TryUseReverseScroll()
    {
        if (!Config.UseReverse || _reverseAttempted)
            return false;

        // Try the reverse scroll whenever the character is returning from town. A recorded
        // town script is no longer required: many servers do not ship one, but the reverse
        // scroll is still the fastest (and sometimes the only) way back to the field.
        if (!_startedFromTown && !_returnFromDeath && !IsInTownRegion())
            return false;

        var now = Kernel.TickCount;

        if (_reverseInventorySyncStartedAt == 0)
            _reverseInventorySyncStartedAt = now;

        // The inventory is sent asynchronously after a respawn; retry for a short while
        // instead of treating the first missing item as "no reverse scroll".
        if (now < _nextReverseUseAttemptAt)
            return true;

        _nextReverseUseAttemptAt = now + ReverseUseRetryInterval;

        // Do not race a buff/skill: the server may reject the item use while an action
        // is still running. Wait for the action to finish (within the sync timeout).
        if (Game.Player.InAction || PacketManager.HasPendingAction(Kernel.Proxy?.Server))
            return true;

        var item = Game.Player.Inventory.GetItem(new TypeIdFilter(3, 3, 3, 3));
        if (item == null)
        {
            if (now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
            {
                LogReverseInventorySyncWait();
                return true;
            }

            _reverseAttempted = true;
            ResetReverseAttemptState();
            LogReverseUnavailable("No scroll");
            return false;
        }

#if !LITE
        // Reserve the inventory for the VIP repair mall so both features do not fight over item usage.
        if (!VipRepairMall.TryReserveInventoryAction(ReverseMallCooldown))
        {
            if (now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
            {
                LogReverseMallWait();
                return true;
            }

            _reverseAttempted = true;
            ResetReverseAttemptState();
            LogReverseUnavailable("Item Mall busy");
            return false;
        }
#endif

        _reverseMallWaitLogged = false;

        var reverseDestination = GetReverseDestination();
        var destination = GetReverseDestinationName(reverseDestination);

        var owner = Kernel.Proxy?.Server;
        var serial = Interlocked.Read(ref _teleportSerial);
        _reverseItemId = item.ItemId;
        _reverseCountBefore = ReverseItemCount();
        var attempt = item.UseToObserved((byte)reverseDestination, -1,
            Kernel.Bot.TokenSource?.Token ?? CancellationToken.None);
        if (attempt.Outcome == ItemUseOutcome.PendingAction)
        {
            LogReverseInventorySyncWait();
            return true; // Not sent: wait for native action completion, not navigation failure.
        }
        if (attempt.Outcome == ItemUseOutcome.PendingOtherUse)
        {
            WaitForOtherItemUse();
            return true;
        }
        if (attempt.Outcome == ItemUseOutcome.NotSent)
        {
            if (!Kernel.Bot.Running) return true;
            BlockReturnToTraining("[Reverse] Request not sent; session unavailable. No fallback movement.");
            return true;
        }
        _reverseAttempted = true;
        _returnFromDeath = false;
        ResetReverseAttemptState();
        _reverseUnknownLogged = false;
        _reverseProgress.Begin(attempt, attempt.Owner ?? owner, Environment.TickCount64, serial);
        _waitingForReverseTeleport = true;
        Log.Notify("[Reverse] One native use submitted to " + destination + "; outcome=" + attempt.Outcome + "; waiting for inventory and actual transfer.");
        return ObservePendingReverse();
    }

    private ReverseDestination GetReverseDestination() => Config.ReverseDestination;

    private int ReverseItemCount() => Game.Player?.Inventory?.GetItems(x => x.ItemId == _reverseItemId).Sum(x => (int)x.Amount) ?? 0;

    private bool ObservePendingReverse()
    {
        if (!_reverseProgress.Pending) return false;
        var count = ReverseItemCount();
        var state = _reverseProgress.Observe(Kernel.Proxy?.Server, Environment.TickCount64, Interlocked.Read(ref _teleportSerial),
            Game.Ready, Game.Player?.Teleportation != null, _reverseCountBefore - count == 1,
            count == _reverseCountBefore, Game.Ready && Game.Player != null && WalkAreaReached());
        if (state is ReverseProgress.Waiting or ReverseProgress.Unknown)
        {
            _waitingForReverseTeleport = true;
            if (state == ReverseProgress.Unknown && !_reverseUnknownLogged)
            {
                _reverseUnknownLogged = true;
                var message = FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Reverse.Unknown",
                    "Reverse outcome unknown; waiting for confirmed inventory/transfer. No retry or walking.");
                Log.Warn(message + "; countBefore=" + _reverseCountBefore + "; currentCount=" + count + "; ready=" + Game.Ready + "; teleporting=" + (Game.Player?.Teleportation != null));
                Log.Status(message);
            }
            return true;
        }
        _waitingForReverseTeleport = false;
        _waitingForOtherItemUse = false;
        _reverseUnknownLogged = false;
        _returnBlocked = false; _returnWarningShown = false;
        if (state == ReverseProgress.Arrived)
        {
            Log.Notify("[Reverse] Actual transfer and one-item consumption confirmed; training area reached.");
            ResetReturnState();
            if (Kernel.Bot.Running) Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            return true;
        }
        else if (state == ReverseProgress.NewSession) ResetReturnState();
        else if (state is ReverseProgress.Unavailable or ReverseProgress.TransferredOutsideArea)
        {
            _reverseAttempted = true;
            Log.Notify("[Reverse] " + state + "; fallback requires Automatic route or an explicitly selected walkscript.");
            if (Config.UseAutoRoute || HasWalkbackScript()) _autoRouteRetryPending = true;
            else BlockReturnToTraining("[Reverse] No permitted fallback route. Enable Automatic route or select a valid walkscript.");
        }
        return false;
    }

    private bool WaitForOtherItemUse()
    {
        var owner = Kernel.Proxy?.Server;
        if (ItemUseEvidence.HasPending(owner))
        {
            if (!_waitingForOtherItemUse)
            {
                _waitingForOtherItemUse = true;
                _otherItemUseDeadline = Environment.TickCount64 + ReverseInventorySyncTimeout;
                Log.Status("Return waiting for a native item response");
            }
            if (Environment.TickCount64 >= _otherItemUseDeadline
                && Kernel.Bot?.Running == true && Kernel.Bot.TokenSource?.IsCancellationRequested == false)
                BlockReturnToTraining("Item response timed out; item use and route remain fenced. "
                    + ItemUseEvidence.DescribePending(owner));
            return true;
        }
        if (_waitingForOtherItemUse)
        {
            _waitingForOtherItemUse = false;
            _otherItemUseDeadline = 0;
            _returnBlocked = false; _returnWarningShown = false;
            ResetReverseAttemptState();
            Log.Notify("[Return] Other item use completed; reevaluating enabled return policy. No Reverse has been sent yet.");
        }
        return false;
    }

    internal void ResumeCombatFromItemWait(bool stationaryInsideCamp)
    {
        if (!stationaryInsideCamp || !_waitingForOtherItemUse || Running || ScriptManager.Running || _returnReason != null
            || _returnBlocked || _autoRouteRetryPending || _returnFromDeath || _waitingForTownSkipDelay
            || _waitingForReverseTeleport || _reverseProgress.Pending || _reverseInventorySyncStartedAt != 0
            || Game.Player?.Teleportation != null || IsInTownRegion()
            || WorldNavigationExecutor.TransitionUnresolved(Kernel.Proxy?.Server, Interlocked.Read(ref _teleportSerial))
            || ItemUseEvidence.BlocksTrainingSkill(Kernel.Proxy?.Server, allowStaleFellowPotion: true))
            return;

        _waitingForOtherItemUse = false;
        _otherItemUseDeadline = 0;
        Log.Notify("[Training] Back inside the training area; releasing only the return wait. Item evidence is preserved.");
    }

    private static void LogReverseUnavailable(string reason) => Log.Warn(
        FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Reverse.Unavailable",
            "Reverse unavailable; walking requires Automatic route or an explicitly selected script.") + " (" + reason + ")");

    private static string GetReverseDestinationName(ReverseDestination destination)
    {
        return destination == ReverseDestination.LastRecallPosition
            ? FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.01f84267fa", "last teleport location")
            : FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.54548082a7", "last death location");
    }

    private static bool IsInTownRegion()
    {
        return RegionInfoManager.IsTownRegion(Game.Player.Movement.Source.Region);
    }

    private void LogReverseInventorySyncWait()
    {
        if (_reverseInventorySyncWaitLogged)
            return;

        _reverseInventorySyncWaitLogged = true;
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.9e4f2268a8", "[Return] Reverse scroll waiting for buffs/inventory sync."));
    }

    private void LogReverseMallWait()
    {
        if (_reverseMallWaitLogged)
            return;

        _reverseMallWaitLogged = true;
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.4c6a93129c", "[Return] Waiting for Item Mall purchase/recovery before scroll."));
    }

    private void ResetReverseAttemptState()
    {
        _reverseInventorySyncStartedAt = 0;
        _nextReverseUseAttemptAt = 0;
        _reverseInventorySyncWaitLogged = false;
        _reverseMallWaitLogged = false;
    }

    private void BlockReturnToTraining(string reason)
    {
        _returnBlocked = true;
        _autoRouteRetryPending = false;

        if (_returnWarningShown)
            return;

        _returnWarningShown = true;
        Log.Status(reason);
        Log.Warn(reason + " Training stopped.");
        // A terminal blocked route is not a running training session. Preserve
        // native unknown-operation fences, but release the worker and update UI.
        if (Kernel.Bot?.Running == true)
        {
            Kernel.Bot.Stop();
            Log.Status(reason);
        }
    }

    private void ResetReturnState()
    {
        _townScriptCompleted = false;
        _startedFromTown = false;
        _waitingForTownSkipDelay = false;
        _townSkipDelayStartedAt = 0;
        _townSkipDelay = 0;
        _reverseAttempted = false;
        _waitingForReverseTeleport = false;
        _waitingForOtherItemUse = false;
        _otherItemUseDeadline = 0;
        _returnFromDeath = false;
        _returnBlocked = false;
        _returnWarningShown = false;
        _returnReason = null;
        _distanceReturnBaseline = 0;
        _autoRouteRetryPending = false;
        _autoRouteAttempts = 0;
        _autoRouteRecoverySource = null; _autoRouteRecoveryPlayer = null; _failedLocalSegments.Clear();
        _correctedWalk = null; _recoveryRun = null;
        _waitingForRouteAction = false;
        _routePreparationDeadline = 0;
        ResetReverseAttemptState();
    }
}

