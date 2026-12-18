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
    private const int WorldArrivalSettlementWaitMs = 4000;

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

    private string _townReturnReason;
    private object _townReturnOwner;
    private CancellationTokenSource _townReturnRun;
    private long _townReturnRevision;
    private long _townReturnRequestedAt;
    private long _townReturnLastScrollAttemptAt;
    private int _townReturnScrollAttempts;
    private bool _townReturnScrollPending;

    private bool _returnBlocked;
    private long _returnPreflightRetryAt;
    private bool _waitingForUnacknowledgedWalk;
    private bool _unacknowledgedWalkReplanned;
    internal bool WaitingForReturnPreflight => _returnPreflightRetryAt != 0 || _waitingForUnacknowledgedWalk
        || WaypointPositions.HasUnsettledScriptMove(Game.Player, Kernel.Proxy, Kernel.Proxy?.Server);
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
    private const int ProvisionalArrivalEvidenceMaxAgeMs = 5000;
    private sealed record TerminalArrivalEvidence(Player Player, Proxy Session, Server Connection,
        CancellationTokenSource Run, uint ActorId, Position Destination, Position Approach,
        long CompletedAtTick, long MoveGeneration, long AcceptedSequence,
        int AcknowledgedMovementCommandCount, ArrivalDecision.Mode WalkingMode, bool RouteGeometryValidated,
        bool TerminalApproachGeometryValidated);
    private TerminalArrivalEvidence _terminalArrivalEvidence;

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
        || WaitingForReturnPreflight
        || _waitingForOtherItemUse
        || _reverseProgress.Pending
        || _townReturnReason != null
        || _townReturnScrollPending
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

        if (_returnBlocked && !WaitingForReturnPreflight && !_reverseProgress.Pending
            && (Config.UseReverse || HasWalkbackScript() || Config.UseAutoRoute))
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
        if (ObserveUnacknowledgedWalk()) return;
        if (_returnBlocked && _returnPreflightRetryAt != 0)
        {
            var player = Game.Player;
            var owner = Kernel.Proxy?.Server;
            if (Environment.TickCount64 < _returnPreflightRetryAt || owner?.IsConnected != true
                || player.Movement.Moving || player.InAction || PacketManager.HasPendingAction(owner)
                || ItemUseEvidence.HasPending(owner))
                return;
            _returnPreflightRetryAt = 0;
            _returnBlocked = false;
            _returnWarningShown = false;
        }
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

            if (TryHandleTownReturnRequest())
                return;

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
        if (_townReturnReason != null || _townReturnScrollPending) return;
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
            var sourceRegion = Game.Player.Movement.Source.Region;
            if (TryUseVerifiedDeparture(sourceRegion))
            {
                _townScriptCompleted = true;
                _startedFromTown = true;
            }
            var townScript = Path.Combine(
                ScriptManager.InitialDirectory,
                "Towns",
                TownScriptRegion(sourceRegion, RegionInfoManager.IsTownRegion(sourceRegion)) + ".rbs"
            );

            if (!_townScriptCompleted && File.Exists(townScript))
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
                    try
                    {
                        if (!PrepareTownScript(townScript, out var connectorLength))
                        {
                            BlockReturnToTraining("[Return] No verified entry to the town script.");
                            return;
                        }
                        ScriptManager.RunTownScript(connectorLength);
                    }
                    finally { TownscriptRunning = false; }

                    if (!Kernel.Bot.Running)
                        return;

                    if (!ScriptManager.LastRunSucceeded) { BlockReturnToTraining("[Return] Town script failed or was cancelled."); return; }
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

    // Operator-authorized one-shot continuation after a verified town run and process update.
    // The stationary Agent spawn must match the supplied character and exact departure sector.
    private static bool TryUseVerifiedDeparture(Region region)
    {
        var value = Environment.GetEnvironmentVariable("FUNSRO_VERIFIED_TOWN_DEPARTURE");
        if (string.IsNullOrEmpty(value)) return false;
        var fields = value.Split('|');
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var sample = WaypointPositions.Read(player, proxy);
        if (fields.Length != 3 || fields[0] != player.Name || !ushort.TryParse(fields[1], out var expectedRegion)
            || expectedRegion != region.Id || !WalkRoutePlan.TryReadMove(fields[2], out var expected)
            || expected.Region.Id != region.Id || player.Movement.Moving || player.InAction
            || player.Teleportation != null || proxy?.Server?.IsConnected != true
            || PacketManager.HasPendingAction(proxy.Server) || ItemUseEvidence.HasPending(proxy.Server)
            || sample is not { Origin: "CharacterSpawnSource" } || !ReferenceEquals(sample.Session, proxy)
            || WaypointPositions.ReadDestination(player, proxy) != null
            || sample.Position.Region.Id != region.Id || sample.Position.DistanceTo(expected) > .25
            || Math.Abs(sample.Position.ZOffset - expected.ZOffset) > 1)
            return false;

        Environment.SetEnvironmentVariable("FUNSRO_VERIFIED_TOWN_DEPARTURE", null);
        Log.Notify($"[Return] Operator-verified town departure accepted at spawn in region {region.Id}.");
        return true;
    }

    internal static ushort TownScriptRegion(Region region, bool isTown)
        => isTown && region.Id == 23089 ? (ushort)23088 : region.Id;

    private static bool PrepareTownScript(string path, out int connectorLength)
    {
        connectorLength = 0;
        ScriptManager.Load(path);
        var commands = ScriptManager.Commands;
        if (commands == null || !string.Equals(ScriptManager.File, path, StringComparison.OrdinalIgnoreCase))
            return false;
        if (ScriptManager.HasTownCheckpoint(path))
            return true;

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var connection = proxy?.Server;
        var run = Kernel.Bot.TokenSource;
        var position = player.Position;
        var sample = WaypointPositions.Read(player, proxy);
        var destination = WaypointPositions.ReadDestination(player, proxy);
        var stationary = !player.Movement.Moving && !player.InAction && player.Teleportation == null;
        var trusted = stationary && sample != null && ReferenceEquals(sample.Session, proxy)
            && (sample.Origin == "CharacterSpawnSource" && destination == null
                || WaypointPositions.CanRecover(sample, proxy, Environment.TickCount64, Game.Ready, true, destination))
            && sample.Position.Region.Id == position.Region.Id && sample.Position.DistanceTo(position) <= 1
            && Math.Abs(sample.Position.ZOffset - position.ZOffset) <= 1;

        if (!TryPrepareTownEntry(commands, position, trusted ? sample.Position : null, out var prepared, out connectorLength))
            return false;
        if (ReferenceEquals(commands, prepared)) return true;
        if (run?.IsCancellationRequested != false || !ReferenceEquals(run, Kernel.Bot.TokenSource)
            || !Game.Ready || !ReferenceEquals(player, Game.Player) || !ReferenceEquals(proxy, Kernel.Proxy)
            || !ReferenceEquals(connection, proxy?.Server) || connection?.IsConnected != true || connection.IsClosing
            || !ReferenceEquals(sample, WaypointPositions.Read(player, proxy))
            || !ReferenceEquals(destination, WaypointPositions.ReadDestination(player, proxy))
            || player.Movement.Moving || player.InAction || player.Teleportation != null
            || PacketManager.HasPendingAction(connection) || ItemUseEvidence.HasPending(connection))
            return false;

        ScriptManager.Load(prepared);
        ScriptManager.File = path;
        return true;
    }

    internal static bool TryPrepareTownEntry(string[] commands, Position current, Position? trustedSource,
        out string[] prepared, out int connectorLength)
    {
        prepared = commands;
        connectorLength = 0;
        var moves = new List<(int Line, Position Point)>();
        for (var index = 0; index < commands.Length; index++)
        {
            var line = commands[index].Trim();
            if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#")) continue;
            if (!WalkRoutePlan.TryReadMove(line, out var point)) break;
            moves.Add((index, point));
        }
        if (moves.Count == 0) return true;

        // A reconnect can place the actor on a later recorded approach point.
        // Only the leading moves may be skipped; never infer that an NPC service ran.
        if (trustedSource is Position verified)
        {
            var reached = moves.FindLastIndex(move => move.Point.Region.Id == verified.Region.Id
                && move.Point.WorldId == verified.WorldId && move.Point.LayerId == verified.LayerId
                && move.Point.DistanceTo(verified) <= .25 && Math.Abs(move.Point.ZOffset - verified.ZOffset) <= 1);
            if (reached > 0)
            {
                prepared = commands.Skip(moves[reached].Line).ToArray();
                return true;
            }
        }

        var first = moves[0].Point;
        if (current.DistanceTo(first) <= 100 && (current.DistanceTo(first) <= .25
            || AutoRoutePathfinder.HasLineOfSight(current, first))) return true;
        Log.Warn($"[Return] Town entry outside first-waypoint range; source={current.Region.Id}/{current.X:0.###},{current.Y:0.###},{current.ZOffset:0.###}; first={first.Region.Id}/{first.X:0.###},{first.Y:0.###},{first.ZOffset:0.###}; distance={current.DistanceTo(first):0.###}m; serverSourceAvailable={trustedSource.HasValue}.");
        if (trustedSource is not Position source || source.Region.IsDungeon
            || !AutoRoutePathfinder.TryResolveEndpoint(source, "Town start", out var resolvedSource, out _)
            || Math.Abs(resolvedSource.ZOffset - source.ZOffset) > 10)
            return false;

        // Only replace the leading movement commands. Every town service remains in the script.
        // Limit planning to nearby waypoints in this region and keep native collision enabled.
        var townRegion = TownScriptRegion(source.Region, true);
        var entryRadius = townRegion == 23088 ? 225 : 100;
        foreach (var entry in moves.Where(move => TownScriptRegion(move.Point.Region, true) == townRegion
                     && source.DistanceTo(move.Point) <= entryRadius)
                     .OrderBy(move => source.DistanceTo(move.Point)).Take(3))
        {
            if (!AutoRoutePathfinder.TryResolveEndpoint(entry.Point, "Town entry", out var resolvedEntry, out _)
                || Math.Abs(resolvedEntry.ZOffset - entry.Point.ZOffset) > 10
                || !AutoRoutePathfinder.TryBuildLocal(source, resolvedEntry, out var connector, out _, gridSize: 2f)
                || resolvedSource.Region.Id != source.Region.Id
                || connector.Any(point => TownScriptRegion(point.Region, true) != townRegion
                    || point.WorldId != source.WorldId || point.LayerId != source.LayerId))
                continue;

            var nextIndex = moves.FindIndex(move => move.Line == entry.Line) + 1;
            if (nextIndex < moves.Count)
            {
                var next = moves[nextIndex].Point;
                if (resolvedEntry.DistanceTo(next) > 100 || resolvedEntry.Region.IsDungeon != next.Region.IsDungeon
                    || !AutoRoutePathfinder.HasLineOfSight(resolvedEntry, next))
                    continue;
            }

            prepared = connector.Select(AutoRoutePathfinder.ToMoveCommand)
                .Concat(commands.Skip(entry.Line + 1)).ToArray();
            // Alexandria ordinary foot connectors use the same fenced, collision-checked
            // native progress as the town body. NPC commands still require server receipts.
            connectorLength = source.Region.Id == 23089 ? 0 : connector.Count;
            Log.Notify($"[Return] Verified local town entry at line {entry.Line + 1}; connectorWaypoints={connector.Count}.");
            return true;
        }
        return false;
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

        _terminalArrivalEvidence = null;
        ScriptManager.Load(Config.WalkScript);
        if (!WalkRoutePlan.TryValidate(ScriptManager.Commands, Game.Player.Position, out var points, out var routeError)
            || !TryGetTrainingAreaPosition(out var trainingDestination)
            || points[^1].Region.Id != trainingDestination.Region.Id
            || points[^1].DistanceTo(trainingDestination) > Math.Max(1, Kernel.Bot.Botbase.Area.Radius))
        {
            BlockReturnToTraining("[Walk] Route preflight failed: " + (routeError ?? "EndpointOutsideTrainingArea") + "; no movement sent.");
            return;
        }
        var walkSource = Game.Player.Position;
        var walkRouteGeometryValidated = AutoRoutePathfinder.Validate(walkSource, points[^1], points, out _);
        var walkTerminalApproachGeometryValidated = walkRouteGeometryValidated
            && AutoRoutePathfinder.Validate(points.Count > 1 ? points[^2] : walkSource, points[^1],
                new[] { points[^1] }, out _);
        Invoke();
        // Execute every recorded point in order; never jump to a nearby later line.
        var run = Kernel.Bot.TokenSource;
        var walkPlayer = Game.Player;
        var walkSession = Kernel.Proxy;
        var walkConnection = walkSession?.Server;
        var walkStartedAt = Environment.TickCount64;
        var walkBaselineMoveGeneration = WaypointPositions.ReadMove(walkPlayer, walkSession, walkConnection)?.Generation ?? 0;
        var walkBaselineSequence = WaypointSequenceBaseline(walkPlayer, walkSession);
        var walkCommands = ScriptManager.Commands?.ToArray() ?? Array.Empty<string>();
        var walkLastMoveLine = LastWalkCommandLine(walkCommands);
        ScriptManager.RunScript(false, false, true, Bundles.Movement.ObstacleRecovery.TryWalk);
        var terminalEvidence = CaptureTerminalArrivalEvidence(walkPlayer, walkSession, walkConnection, run,
            trainingDestination, points[^1], points.Count, walkLastMoveLine, walkStartedAt,
            walkBaselineMoveGeneration, walkBaselineSequence,
            routeGeometryValidated: walkRouteGeometryValidated,
            terminalApproachGeometryValidated: walkTerminalApproachGeometryValidated,
            allowUnsettledTerminalFailure: ScriptManager.LastMovementFailure == "RegionTransitionUnsettled"
                && ScriptManager.CurrentLineIndex == walkLastMoveLine,
            strictVerified: true);
        if (run?.IsCancellationRequested != false || !ReferenceEquals(run, Kernel.Bot.TokenSource)) return;
        if (!ScriptManager.LastRunSucceeded)
        {
            if (HoldUnacknowledgedWalk()) return;
            if (TryConfirmProvisionalTrainingArrival(trainingDestination, terminalEvidence, points.Count))
            {
                LogProvisionalTrainingArrival(trainingDestination, noMovementDispatched: false);
                ResetReturnState();
                return;
            }
            if (ScriptManager.LastCorrectedWalk != null) _autoRouteAttempts++;
            if (!TryQueueCorrectedWalk())
                BlockReturnToTraining("[Walk] Walk script halted: " + (ScriptManager.LastMovementFailure ?? "CancelledOrUnknown") + ".");
            return;
        }

        if (WalkAreaReached())
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.6eed13ab6a", "[Return] Reached training area; resuming."));
            Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            ResetReturnState();
            return;
        }

        if (TryConfirmProvisionalTrainingArrival(trainingDestination, terminalEvidence, points.Count))
        {
            LogProvisionalTrainingArrival(trainingDestination, noMovementDispatched: false);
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
        if (!TryGetTrainingAreaPosition(out var destination)) return false;
        var radius = Math.Max(1, Kernel.Bot.Botbase.Area.Radius);
        if (!requireStoppedEvidence)
        {
            var sample = WaypointPositions.Read(player, proxy);
            if (sample == null || !ReferenceEquals(sample.Session, proxy)) return false;
            var inputs = new ArrivalDecision.Inputs
            {
                CurrentRegionId = sample.Position.Region.Id,
                ConfiguredRegionId = destination.Region.Id,
                Center = destination,
                Radius = radius,
                Position = sample.Position,
                Source = ArrivalDecision.SampleSource.ConfirmedPhysical,
                SampleAgeMs = Environment.TickCount64 - sample.Tick,
                MaxSampleAgeMs = 5000,
                SessionMatches = ReferenceEquals(sample.Session, proxy),
                MovementStopped = !player.Movement.Moving,
                MovementOwnershipClear = true,
                SettlementEvidenceAvailable = true,
            };
            return ArrivalDecision.IsAccepted(inputs);
        }
        var stopped = WaypointPositions.Read(player, proxy);
        return WaypointPositions.CanRecover(stopped, proxy, Environment.TickCount64, Game.Ready,
            !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy))
            && stopped != null && ReferenceEquals(stopped.Session, proxy)
            && stopped.Position.Region.Id == destination.Region.Id && stopped.Position.DistanceTo(destination) <= radius;
    }

    internal static bool TryGetTrainingAreaPosition(out Position destination)
    {
        destination = default;
        var area = Kernel.Bot?.Botbase?.Area;
        if (area == null || !area.Value.IsValidDestination())
            return false;
        destination = area.Value.Position;
        return true;
    }


    /// <summary>
    ///     Plans and executes the route to <paramref name="destination"/> one leg at a time.
    ///     After each gate crossing the bot is already at the arrival region; routing for the
    ///     next segment happens from the confirmed arrival position, not from the original start.
    ///     Returns true when the loop terminated (success, blocked, or cancelled).
    ///     Returns false only when even the first leg could not be planned, so the
    ///     caller can fall back to the existing full-plan path.
    /// </summary>
    private bool RunRollingWorldRoute(FunSro.Core.Objects.Position source,
        FunSro.Core.Objects.Position destination, bool allowTeleport, int feeBudget, bool unlimitedFees)
    {
        var usedGates = new System.Collections.Generic.HashSet<(int, int)>();
        const int MaxLegs = 12;
        int? effectiveBudget = unlimitedFees ? null : feeBudget;
        var current = source;
        for (int leg = 0; leg < MaxLegs; leg++)
        {
            if (!WorldNavigationPlanner.TryPlanFirstLeg(current, destination,
                    allowTeleport, effectiveBudget, unlimitedFees, usedGates,
                    out var legPlan, out var legError))
            {
                if (leg == 0) return false; // No first leg — caller falls back to full planner
                BlockReturnToTraining("[RollingRoute] No further leg planned: " + legError);
                return true;
            }
            Log.Notify($"[RollingRoute] Leg {leg + 1}: steps={legPlan.Steps.Count} fee={legPlan.Fee}");
            var executed = WorldNavigationExecutor.ExecuteFirstLeg(legPlan,
                () => System.Threading.Interlocked.Read(ref _teleportSerial),
                out var teleportOccurred, out var execError);
            if (!executed)
            {
                BlockReturnToTraining("[RollingRoute] Leg execution failed: " + execError);
                return true;
            }
            if (!teleportOccurred)
                break; // Pure walk leg — check arrival below.
            var sample = FunSro.Core.Components.WaypointPositions.Read(Game.Player, Kernel.Proxy);
            if (sample == null || !Game.Ready || !Kernel.Bot.Running)
                return true;
            current = sample.Position;
            var gateStep = legPlan.Steps.Find(s => s.Kind == "teleport");
            if (gateStep?.Teleport != null)
                usedGates.Add((gateStep.Teleport.OwnerTeleport, gateStep.Teleport.TargetTeleport));
            if (!unlimitedFees)
                effectiveBudget = effectiveBudget.HasValue ? effectiveBudget.Value - (int)legPlan.Fee : null;
            Log.Notify($"[RollingRoute] Arrived after gate; re-planning from region={current.Region.Id}");
        }
        if (WalkAreaReached())
        {
            Log.Notify("[RollingRoute] Training area reached; resuming.");
            Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            ResetReturnState();
            return true;
        }
        if (TryGetTrainingAreaPosition(out var dest) && TryConfirmPlannedArrival(dest, out _))
        {
            Log.Notify("[RollingRoute] Training area confirmed by planned arrival; resuming.");
            ResetReturnState();
            return true;
        }
        _autoRouteAttempts++;
        _autoRouteRetryPending = _autoRouteAttempts < MaxAutoRouteAttempts;
        if (!_autoRouteRetryPending)
            BlockReturnToTraining("[RollingRoute] MaxLegs reached without confirmed arrival.");
        else
            Log.Warn($"[RollingRoute] Not there yet; recalculating ({_autoRouteAttempts}/{MaxAutoRouteAttempts}).");
        return true;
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
        if (!TryGetTrainingAreaPosition(out var destination))
        {
            BlockReturnToTraining("[Return] Selected Training Area is not initialized; no route planned.");
            return;
        }
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.b55cf2ecdc", "[Return] Calculating route from {0} to {1}...", source, destination));

        // For non-local routes: use rolling leg-by-leg planning so the first movement
        // is dispatched immediately without waiting for a full multi-km A* plan.
        if (!recoveringLocal)
        {
            var allowTeleport = PlayerConfig.Get("FunSro.Training.checkAllowNpcTeleports", false);
            var feeBudget = PlayerConfig.Get("FunSro.Training.NpcTeleportFeeBudget", 0);
            var unlimitedFees = PlayerConfig.Get(WorldNavigationPlanner.UnlimitedFeesKey, false);
            if (RunRollingWorldRoute(source, destination, allowTeleport, feeBudget, unlimitedFees))
                return;
        }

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
            // Rolling path: plan the first reachable leg, execute it, re-plan from arrival.
            // This dispatches movement immediately instead of waiting for a full multi-km plan.
            var allowTeleport = PlayerConfig.Get("FunSro.Training.checkAllowNpcTeleports", false);
            var feeBudget = PlayerConfig.Get("FunSro.Training.NpcTeleportFeeBudget", 0);
            var unlimitedFees = PlayerConfig.Get(WorldNavigationPlanner.UnlimitedFeesKey, false);
            if (RunRollingWorldRoute(source, destination, allowTeleport, feeBudget, unlimitedFees))
                return;
            // Rolling path could not plan even the first leg â€” fall back to the full planner so
            // the existing walkscript fallback and WaitForReturnPreflight still apply.
            var worldError = default(string);
            if(WorldNavigationPlanner.TryPlanWithFeePolicy(source,destination,
                allowTeleport, feeBudget, unlimitedFees, out var world, out worldError))
            {
                Log.Notify($"[WorldNav] Fully validated plan: stages={world.Steps.Count}; fee={world.Fee}; NavLinkSHA256={world.DataHash??"none"}");
                var session = Kernel.Proxy;
                var connection = session?.Server;
                var run = Kernel.Bot.TokenSource;
                var cancellation = run?.Token ?? new CancellationToken(true);
                var terminalStep = world.Steps.Count > 0 ? world.Steps[^1] : null;
                var terminalWorldWalk = terminalStep?.Kind == "walk" && terminalStep.Waypoints is { Count: > 0 }
                    && terminalStep.To.Region.Id == destination.Region.Id
                    && terminalStep.To.DistanceTo(destination) <= Math.Max(1, Kernel.Bot.Botbase.Area.Radius)
                    && terminalStep.Waypoints[^1].Region.Id == terminalStep.To.Region.Id
                    && terminalStep.Waypoints[^1].DistanceTo(terminalStep.To) <= 1;
                var worldRouteGeometryValidated = terminalWorldWalk
                    && world.Steps.Where(step => step.Kind == "walk").All(step => step.Waypoints is { Count: > 0 }
                        && AutoRoutePathfinder.Validate(step.From, step.To, step.Waypoints, out _));
                var worldTerminalApproachGeometryValidated = terminalWorldWalk
                    && AutoRoutePathfinder.Validate(terminalStep.Waypoints.Count > 1
                        ? terminalStep.Waypoints[^2] : terminalStep.From, terminalStep.Waypoints[^1],
                        new[] { terminalStep.Waypoints[^1] }, out _);
                var worldMovementCount = world.Steps.Where(step => step.Kind == "walk")
                    .Sum(step => step.Waypoints?.Count ?? 0);
                var worldStartedAt = Environment.TickCount64;
                var worldBaselineMoveGeneration = WaypointPositions.ReadMove(Game.Player, session, connection)?.Generation ?? 0;
                var worldBaselineSequence = WaypointSequenceBaseline(Game.Player, session);
                _terminalArrivalEvidence = null;
                var worldExecuted = WorldNavigationExecutor.Execute(world, () => Interlocked.Read(ref _teleportSerial), out worldError);
                var worldTerminalEvidence = terminalWorldWalk
                    ? CaptureTerminalArrivalEvidence(Game.Player, session, connection, run, destination,
                        terminalStep.Waypoints[^1], worldMovementCount, -1, worldStartedAt,
                        worldBaselineMoveGeneration, worldBaselineSequence,
                        routeGeometryValidated: worldRouteGeometryValidated,
                        terminalApproachGeometryValidated: worldTerminalApproachGeometryValidated,
                        allowUnsettledTerminalFailure: !worldExecuted && ScriptManager.LastMovementFailure == "RegionTransitionUnsettled",
                        strictVerified: PlayerConfig.Get("FunSro.Training.RequireServerWaypointEvidence", false))
                    : null;
                if (worldExecuted)
                {
                    // The verified teleport may replace the player object before the final walk.
                    var player = Game.Player;
                    bool CurrentWorldRun() => !cancellation.IsCancellationRequested && Kernel.Bot.Running
                        && ReferenceEquals(run, Kernel.Bot.TokenSource) && ReferenceEquals(player, Game.Player)
                        && ReferenceEquals(session, Kernel.Proxy) && ReferenceEquals(connection, session?.Server)
                        && connection?.IsConnected == true;
                    var deadline = Environment.TickCount64 + WorldArrivalSettlementWaitMs;
                    while (CurrentWorldRun())
                    {
                        var sample = WaypointPositions.Read(player, session);
                        var accepted = WaypointPositions.ReadDestination(player, session);
                        if (Game.Ready && player.Teleportation == null && !player.InAction
                            && !PacketManager.HasPendingAction(connection)
                            && !WaypointPositions.HasUnsettledScriptMove(player, session, connection)
                            && TryConfirmPlannedArrival(destination, out var confirmed)
                            && ReferenceEquals(sample, confirmed)
                            && IsWorldArrivalSettlement(sample, accepted)
                            && CurrentWorldRun())
                        {
                            Log.Notify($"[WorldNav] Training area reached; region={sample.Position.Region.Id}; serverSample={sample.Origin}; distance={sample.Position.DistanceTo(destination):0.0}m; resuming Training.");
                            ResetReturnState();
                            return;
                        }
                        if (Environment.TickCount64 >= deadline || cancellation.WaitHandle.WaitOne(25)) break;
                    }
                    if (!CurrentWorldRun()) return;
                    if (TryConfirmProvisionalTrainingArrival(destination, worldTerminalEvidence, worldMovementCount))
                    {
                        LogProvisionalTrainingArrival(destination, noMovementDispatched: false);
                        ResetReturnState();
                        return;
                    }
                    worldError = "No server position inside the training radius";
                }
                else if (TryConfirmProvisionalTrainingArrival(destination, worldTerminalEvidence, worldMovementCount))
                {
                    LogProvisionalTrainingArrival(destination, noMovementDispatched: false);
                    ResetReturnState();
                    return;
                }
                if (worldError == ScriptManager.LastMovementFailure && HoldUnacknowledgedWalk()) return;
                BlockReturnToTraining("[Route] Native route execution failed: "+worldError+"; no fallback over an unresolved transition.");
                return;
            }
            if(HasWalkbackScript())
            {
                Log.Notify("[Route] Automatic route unavailable: "+(worldError??error)+"; validating selected walkscript instead.");
                RunSelectedWalkScript();
                return;
            }
            WaitForReturnPreflight("[Route] Automatic route unavailable: "+(worldError??error)+"; no permitted fallback script.");
            return;
        }

        if (IsNoMovementRoute(route, source))
        {
            var noMovementPhysicallyReached = recoveringLocal
                ? WalkAreaReached(requireStoppedEvidence: true)
                : TryConfirmPlannedArrival(destination, out _);
            if (noMovementPhysicallyReached)
            {
                Log.Notify("[Return] Empty route; existing verified arrival accepted without movement dispatch.");
                ResetReturnState();
                return;
            }
            if (!recoveringLocal && TryConfirmProvisionalTrainingArrival(destination, _terminalArrivalEvidence, plannedWaypointCount: 0))
            {
                LogProvisionalTrainingArrival(destination, noMovementDispatched: true);
                ResetReturnState();
                return;
            }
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

        var routePlayer = Game.Player;
        var routeSession = Kernel.Proxy;
        var routeConnection = routeSession?.Server;
        var routeRun = Kernel.Bot.TokenSource;
        var routeCommands = route.Select(AutoRoutePathfinder.ToMoveCommand).ToArray();
        if (!WalkRoutePlan.TryValidate(routeCommands, routePlayer.Position, out var validatedRoute, out var routeGeometryError)
            || validatedRoute.Count != route.Count
            || validatedRoute[^1].Region.Id != destination.Region.Id
            || validatedRoute[^1].DistanceTo(destination) > Math.Max(1, Kernel.Bot.Botbase.Area.Radius))
        {
            BlockReturnToTraining("[AutoRoute] Terminal route geometry preflight failed: " + (routeGeometryError ?? "EndpointOutsideTrainingArea") + "; no movement sent.");
            return;
        }
        var routeGeometryValidated = AutoRoutePathfinder.Validate(routePlayer.Position, validatedRoute[^1], validatedRoute, out _);
        var terminalApproachGeometryValidated = routeGeometryValidated
            && AutoRoutePathfinder.Validate(validatedRoute.Count > 1 ? validatedRoute[^2] : routePlayer.Position,
                validatedRoute[^1], new[] { validatedRoute[^1] }, out _);
        var routeStartedAt = Environment.TickCount64;
        var routeBaselineMoveGeneration = WaypointPositions.ReadMove(routePlayer, routeSession, routeConnection)?.Generation ?? 0;
        var routeBaselineSequence = WaypointSequenceBaseline(routePlayer, routeSession);
        var sourceSequence = WaypointPositions.Read(routePlayer, routeSession)?.Sequence ?? 0;
        _terminalArrivalEvidence = null;
        ScriptManager.Load(routeCommands);
        if (recoveringLocal)
            ScriptManager.RunScript(false, false, true, Bundles.Movement.ObstacleRecovery.TryWalk, requireServerArrival: true);
        else
            ScriptManager.RunValidatedWorldWalk();
        var terminalEvidence = !recoveringLocal
            ? CaptureTerminalArrivalEvidence(routePlayer, routeSession, routeConnection, routeRun, destination,
                validatedRoute[^1], validatedRoute.Count, routeCommands.Length - 1, routeStartedAt,
                routeBaselineMoveGeneration, routeBaselineSequence,
                routeGeometryValidated: routeGeometryValidated,
                terminalApproachGeometryValidated: terminalApproachGeometryValidated,
                allowUnsettledTerminalFailure: ScriptManager.LastMovementFailure == "RegionTransitionUnsettled"
                    && ScriptManager.CurrentLineIndex == routeCommands.Length - 1,
                strictVerified: PlayerConfig.Get("FunSro.Training.RequireServerWaypointEvidence", false))
            : null;
        if (routeRun?.IsCancellationRequested != false || !ReferenceEquals(routeRun, Kernel.Bot.TokenSource)
            || !ReferenceEquals(routeSession, Kernel.Proxy) || !ReferenceEquals(routeConnection, Kernel.Proxy?.Server))
            return;
        if (!ScriptManager.LastRunSucceeded)
        {
            var failure = ScriptManager.LastMovementFailure;
            if (HoldUnacknowledgedWalk() || TryQueueCorrectedWalk()) return;
            if (!recoveringLocal && TryConfirmProvisionalTrainingArrival(destination, terminalEvidence, route.Count))
            {
                LogProvisionalTrainingArrival(destination, noMovementDispatched: false);
                ResetReturnState();
                return;
            }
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

        var physicallyReached = recoveringLocal
            ? WalkAreaReached(true)
            : TryConfirmPlannedArrival(destination, out _);
        if (physicallyReached)
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.LoopBundle.091b7e7874", "[Return] Reached training area by automatic route; resuming."));
            Log.Status(FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro.Training", "Status.Training", "Training"));
            ResetReturnState();
            return;
        }

        if (!recoveringLocal && TryConfirmProvisionalTrainingArrival(destination, terminalEvidence, route.Count))
        {
            LogProvisionalTrainingArrival(destination, noMovementDispatched: false);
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

    private static long WaypointSequenceBaseline(Player player, Proxy session)
    {
        var last = WaypointPositions.Read(player, session);
        var accepted = WaypointPositions.ReadDestination(player, session);
        return Math.Max(last?.Sequence ?? 0, accepted?.Sequence ?? 0);
    }

    private static int LastWalkCommandLine(IReadOnlyList<string> commands)
    {
        var last = -1;
        if (commands == null) return last;
        for (var i = 0; i < commands.Count; i++)
            if (WalkRoutePlan.TryReadMove(commands[i], out _)) last = i;
        return last;
    }

    internal static bool IsNoMovementRoute(IReadOnlyList<Position> route, Position source)
    {
        if (route == null || route.Count == 0) return true;
        if (route.Count != 1 || route[0].Region.Id != source.Region.Id) return false;
        var distance = source.DistanceTo(route[0]);
        return double.IsFinite(distance) && distance <= .75;
    }

    private TerminalArrivalEvidence CaptureTerminalArrivalEvidence(Player player, Proxy session,
        Server connection, CancellationTokenSource run, Position destination, Position approach,
        int plannedWaypointCount, int terminalCommandLine, long startedAt, long baselineMoveGeneration,
        long baselineSequence, bool routeGeometryValidated, bool terminalApproachGeometryValidated,
        bool allowUnsettledTerminalFailure, bool strictVerified)
    {
        var now = Environment.TickCount64;
        bool CurrentOwner() => Game.Ready && Kernel.Bot?.Running == true
            && run?.IsCancellationRequested == false && ReferenceEquals(run, Kernel.Bot.TokenSource)
            && ReferenceEquals(player, Game.Player) && ReferenceEquals(session, Kernel.Proxy)
            && ReferenceEquals(connection, session?.Server) && connection?.IsConnected == true;
        if (!CurrentOwner() || plannedWaypointCount <= 0 || startedAt > now
            || !routeGeometryValidated || !terminalApproachGeometryValidated
            || destination.Region.Id != approach.Region.Id
            || approach.DistanceTo(destination) > Math.Max(1, Kernel.Bot.Botbase.Area.Radius))
            return null;

        var completedNormally = ScriptManager.LastRunSucceeded
            && (terminalCommandLine < 0 || ScriptManager.CurrentLineIndex > terminalCommandLine);
        var failedAtTerminalSettlement = allowUnsettledTerminalFailure
            && ScriptManager.LastMovementFailure == "RegionTransitionUnsettled"
            && (terminalCommandLine < 0 || ScriptManager.CurrentLineIndex == terminalCommandLine);
        if (!completedNormally && !failedAtTerminalSettlement) return null;

        var move = WaypointPositions.ReadMove(player, session, connection);
        var accepted = WaypointPositions.ReadDestination(player, session);
        if (move == null || move.Generation <= baselineMoveGeneration || move.Baseline < baselineSequence
            || move.Tick < startedAt || move.Opcode != 0x7021 || move.Kind is not ("Script" or "TownConnector")
            || move.MoveCallback != true || !WaypointPositions.ConfirmsMove(move, accepted)
            || accepted == null || accepted.Sequence <= baselineSequence || accepted.Tick < startedAt
            || move.Goal.Region.Id != approach.Region.Id || move.Goal.DistanceTo(approach) > .75
            || !CurrentOwner())
            return null;

        var evidence = new TerminalArrivalEvidence(player, session, connection, run, player.UniqueId,
            destination, approach, now, move.Generation, accepted.Sequence, 1,
            strictVerified ? ArrivalDecision.Mode.StrictVerified : ArrivalDecision.Mode.NativeEstimated,
            routeGeometryValidated, terminalApproachGeometryValidated);
        _terminalArrivalEvidence = evidence;
        return evidence;
    }

    private bool TryConfirmProvisionalTrainingArrival(Position destination,
        TerminalArrivalEvidence evidence, int plannedWaypointCount)
    {
        if (evidence == null || evidence.WalkingMode != ArrivalDecision.Mode.NativeEstimated
            || evidence.AcknowledgedMovementCommandCount <= 0 || plannedWaypointCount < 0)
            return false;

        var player = Game.Player;
        var session = Kernel.Proxy;
        var connection = session?.Server;
        var run = Kernel.Bot?.TokenSource;
        var now = Environment.TickCount64;
        if (!Game.Ready || Kernel.Bot?.Running != true || player == null
            || !ReferenceEquals(player, evidence.Player) || !ReferenceEquals(session, evidence.Session)
            || !ReferenceEquals(connection, evidence.Connection) || connection?.IsConnected != true
            || !ReferenceEquals(run, evidence.Run) || run?.IsCancellationRequested != false
            || player.UniqueId != evidence.ActorId || player.Teleportation != null || player.Exchanging
            || player.State.ScrollState != ScrollState.Cancel
            || destination.Region.Id != evidence.Destination.Region.Id
            || destination.DistanceTo(evidence.Destination) > .01
            || evidence.CompletedAtTick > now || now - evidence.CompletedAtTick > ProvisionalArrivalEvidenceMaxAgeMs
            || !evidence.RouteGeometryValidated || !evidence.TerminalApproachGeometryValidated)
            return false;

        var area = Kernel.Bot.Botbase?.Area;
        if (area == null || !area.Value.IsValidDestination()) return false;
        var radius = Math.Max(1, area.Value.Radius);
        var move = WaypointPositions.ReadMove(player, session, connection);
        var accepted = WaypointPositions.ReadDestination(player, session);
        if (move == null || move.Generation != evidence.MoveGeneration || move.Opcode != 0x7021
            || move.MoveCallback != true || !WaypointPositions.ConfirmsMove(move, accepted)
            || accepted?.Sequence != evidence.AcceptedSequence
            || move.Goal.Region.Id != evidence.Approach.Region.Id || move.Goal.DistanceTo(evidence.Approach) > .75)
            return false;

        var unsettledMovement = player.Movement.Moving
            || WaypointPositions.HasUnsettledScriptMove(player, session, connection)
            || Bundles.Movement.HasUnsettledMovement || ScriptManager.Running;
        var unresolvedAction = player.InAction || PacketManager.HasPendingAction(connection)
            || ItemUseEvidence.HasPending(connection) || player.Teleportation != null || player.Exchanging
            || player.State.ScrollState != ScrollState.Cancel
            || WorldNavigationExecutor.TransitionUnresolved(connection, Interlocked.Read(ref _teleportSerial));
        var latest = WaypointPositions.Read(player, session);
        var contradictory = HasContradictoryServerPosition(latest, evidence.AcceptedSequence, destination, radius);
        var inputs = new ArrivalDecision.Inputs
        {
            WalkingMode = evidence.WalkingMode,
            CurrentRegionId = player.Position.Region.Id,
            ConfiguredRegionId = destination.Region.Id,
            Center = destination,
            Radius = radius,
            Position = player.Position,
            Source = ArrivalDecision.SampleSource.EstimatedModel,
            SampleAgeMs = now - evidence.CompletedAtTick,
            MaxSampleAgeMs = ProvisionalArrivalEvidenceMaxAgeMs,
            SessionMatches = ReferenceEquals(player, Game.Player) && ReferenceEquals(session, Kernel.Proxy)
                && ReferenceEquals(connection, session?.Server),
            MovementStopped = !player.Movement.Moving,
            MovementOwnershipClear = !unsettledMovement,
            SettlementEvidenceAvailable = false,
            MovementAcknowledged = evidence.AcknowledgedMovementCommandCount > 0,
            NativeMovementIdle = !player.Movement.Moving,
            ActorSessionConnectionValid = ReferenceEquals(player, evidence.Player)
                && player.UniqueId == evidence.ActorId && ReferenceEquals(session, evidence.Session)
                && ReferenceEquals(connection, evidence.Connection) && connection?.IsConnected == true
                && ReferenceEquals(run, evidence.Run) && run?.IsCancellationRequested == false,
            RouteGeometryValidated = evidence.RouteGeometryValidated,
            TerminalApproachGeometryValidated = evidence.TerminalApproachGeometryValidated,
            NoUnresolvedAction = !unresolvedAction,
            NoContradictoryServerEvidence = !contradictory,
        };
        return plannedWaypointCount == 0
            ? ArrivalDecision.IsAcceptedWithoutMovementDispatch(plannedWaypointCount, inputs)
            : ArrivalDecision.IsAccepted(inputs);
    }

    internal static bool HasContradictoryServerPosition(WaypointPositions.Sample sample,
        long acceptedSequence, Position destination, double radius)
        => IsContradictoryServerPosition(sample, acceptedSequence, destination, radius);

    internal static bool IsContradictoryServerPosition(WaypointPositions.Sample sample,
        long acceptedSequence, Position destination, double radius)
    {
        if (sample == null || sample.Sequence <= acceptedSequence
            || sample.Origin is not ("3028Source" or "B023StopPosition" or "CharacterSpawnSource"))
            return false;
        var distance = sample.Position.DistanceTo(destination);
        return sample.Position.Region.Id != destination.Region.Id || !double.IsFinite(distance)
            || !double.IsFinite(radius) || radius < 0 || distance > radius;
    }

    private static void LogProvisionalTrainingArrival(Position destination, bool noMovementDispatched)
    {
        var player = Game.Player;
        var distance = player?.Position.DistanceTo(destination) ?? double.NaN;
        var message = $"[Return] PROVISIONAL Native Estimated Training arrival accepted; region={destination.Region.Id}; modelDistance={distance:0.0}m; no physical coordinate was written to the waypoint ledger; movementDispatched={!noMovementDispatched}.";
        Log.Warn(message);
        Log.Status(message);
    }
    private bool TryConfirmPlannedArrival(Position destination, out WaypointPositions.Sample sample)
    {
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        sample = WaypointPositions.Read(player, proxy);
        return WalkAreaReached() && sample != null && ReferenceEquals(sample.Session, proxy)
            && sample.Position.Region.Id == destination.Region.Id
            && sample.Position.DistanceTo(destination) <= Math.Max(1, Kernel.Bot.Botbase.Area.Radius);
    }

    internal static bool IsWorldArrivalSettlement(WaypointPositions.Sample sample, WaypointPositions.Sample accepted)
        => sample != null && (accepted == null
            ? sample.Origin is "CharacterSpawnSource" or "B023StopPosition" or "3028Source"
            : ReferenceEquals(sample.Session, accepted.Session) && sample.Sequence > accepted.Sequence
                && sample.Origin is "B023StopPosition" or "3028Source");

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
        // An unresolved targeted Fellow dose does not fence the return route: the
        // server applies those without a B04C. A fresh or ambiguous request does.
        if (ItemUseEvidence.HasBlockingUse(owner))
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

    private bool HoldUnacknowledgedWalk()
    {
        if (ScriptManager.LastMovementFailure != "MovementOutcomeUnknown") return false;
        _waitingForUnacknowledgedWalk = true;
        _returnBlocked = true;
        Kernel.Bot.SetTrainingActionsAllowed(false);
        const string message = "[Return] Movement outcome unknown; waiting for authoritative stopped position.";
        Log.Status(message);
        Log.Warn(message);
        return true;
    }

    private bool ObserveUnacknowledgedWalk()
    {
        var player = Game.Player;
        var session = Kernel.Proxy;
        var connection = session?.Server;
        if (!_waitingForUnacknowledgedWalk)
        {
            if (!WaypointPositions.HasUnsettledScriptMove(player, session, connection)) return false;
            _waitingForUnacknowledgedWalk = true;
            _returnBlocked = true;
        }
        Kernel.Bot.SetTrainingActionsAllowed(false);
        if (_unacknowledgedWalkReplanned || connection?.IsConnected != true || player.InAction
            || player.Teleportation != null || PacketManager.HasPendingAction(connection)
            || !WaypointPositions.TryReconcileUnsettledScriptMove(player, session, connection, Environment.TickCount64, out var stop))
            return true;
        _waitingForUnacknowledgedWalk = false;
        _unacknowledgedWalkReplanned = true;
        _returnBlocked = false;
        Log.Notify($"[Return] Prior walk reconciled by {stop.Origin}; one replan from the stopped position.");
        return false;
    }

    private void WaitForReturnPreflight(string reason)
    {
        _returnBlocked = true;
        _returnPreflightRetryAt = Environment.TickCount64 + 60_000;
        Kernel.Bot.SetTrainingActionsAllowed(false);
        Log.Status("Waiting for a safe Return route");
        Log.Warn(reason + " Return remains required; route planning will be retried in 60 seconds.");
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

    private void ClearTownReturnState()
    {
        var run = _townReturnRun;
        var revision = _townReturnRevision;
        _townReturnReason = null;
        _townReturnOwner = null;
        _townReturnRun = null;
        _townReturnRevision = 0;
        _townReturnRequestedAt = 0;
        _townReturnLastScrollAttemptAt = 0;
        _townReturnScrollAttempts = 0;
        _townReturnScrollPending = false;
        if (run != null)
            Kernel.Bot?.ClearTownReturnRequest(run, revision);
    }

    private bool SyncTownReturnRequest()
    {
        var bot = Kernel.Bot;
        var run = bot?.TokenSource;
        var server = Kernel.Proxy?.Server;
        var revision = bot?.StopRevision ?? 0;
        var reason = bot?.GetTownReturnReason(server, run, revision);
        if (string.IsNullOrEmpty(reason))
        {
            if (_townReturnRun != null
                && (!ReferenceEquals(_townReturnRun, run) || _townReturnRevision != revision || !ReferenceEquals(_townReturnOwner, server)))
                ClearTownReturnState();
            return _townReturnReason != null;
        }

        if (_townReturnReason != null
            && ReferenceEquals(_townReturnRun, run)
            && _townReturnRevision == revision
            && ReferenceEquals(_townReturnOwner, server))
            return true;

        _townReturnReason = reason;
        _townReturnOwner = server;
        _townReturnRun = run;
        _townReturnRevision = revision;
        _townReturnRequestedAt = Environment.TickCount64;
        _townReturnLastScrollAttemptAt = 0;
        _townReturnScrollAttempts = 0;
        _townReturnScrollPending = false;
        Log.Notify($"[Return] Town return requested; reason={reason}.");
        return true;
    }

    private bool TryHandleTownReturnRequest()
    {
        if (!SyncTownReturnRequest())
            return false;

        var bot = Kernel.Bot;
        var run = bot?.TokenSource;
        var server = Kernel.Proxy?.Server;
        if (bot?.Running != true || run == null || server?.IsConnected != true
            || !ReferenceEquals(run, _townReturnRun) || _townReturnRevision != bot.StopRevision
            || !ReferenceEquals(server, _townReturnOwner))
        {
            ClearTownReturnState();
            return false;
        }

        var player = Game.Player;
        if (player == null || !Game.Ready)
            return true;

        if (IsInTownRegion())
        {
            // Town arrival observed; hand off to existing town script flow.
            ClearTownReturnState();
            return false;
        }

        if (player.Teleportation != null)
        {
            _townReturnScrollPending = true;
            return true;
        }

        if (_townReturnScrollPending)
        {
            if (player.State.ScrollState != ScrollState.Cancel)
                return true;

            if (IsInTownRegion())
            {
                ClearTownReturnState();
                return false;
            }

            // Scroll finished/cancelled but we are not in town yet. If the item-use
            // outcome is still pending/unknown, keep waiting; otherwise clear pending
            // and allow a bounded retry through the same safe primitive.
            if (ItemUseEvidence.HasPending(server))
                return true;

            _townReturnScrollPending = false;
        }

        if (player.State.ScrollState != ScrollState.Cancel)
            return true;

        if (player.InAction || player.Exchanging || player.Untouchable || player.Movement.Moving
            || PacketManager.HasPendingAction(server) || ItemUseEvidence.HasBlockingUse(server)
            || Bundles.Movement.HasUnsettledMovement)
            return true;

        var ordinaryScroll = player.Inventory.GetItem(player.IsOrdinaryReturnScroll);
        if (ordinaryScroll == null)
        {
            BlockReturnToTraining($"[Return] Town return blocked; reason={_townReturnReason}; ordinary Return Scroll unavailable. No verified field-to-town fallback is configured.");
            ClearTownReturnState();
            return true;
        }

        if (_townReturnScrollAttempts >= 3)
        {
            BlockReturnToTraining($"[Return] Town return blocked; reason={_townReturnReason}; ordinary Return Scroll could not be confirmed after {_townReturnScrollAttempts} attempts. No verified field-to-town fallback is configured.");
            ClearTownReturnState();
            return true;
        }

        var now = Environment.TickCount64;
        if (now - _townReturnLastScrollAttemptAt < 750)
            return true;
        _townReturnLastScrollAttemptAt = now;
        _townReturnScrollAttempts++;

        var previousTrainingActionsAllowed = bot.TrainingActionsAllowed;
        if (!previousTrainingActionsAllowed)
            bot.SetTrainingActionsAllowed(true);
        bool used;
        try
        {
            used = player.UseReturnScroll();
        }
        finally
        {
            if (!previousTrainingActionsAllowed)
                bot.SetTrainingActionsAllowed(false);
        }

        if (used)
        {
            _townReturnScrollPending = true;
            Log.Notify($"[Return] Town return scroll submitted; reason={_townReturnReason}.");
            return true;
        }

        if (player.State.ScrollState != ScrollState.Cancel || player.Teleportation != null)
        {
            _townReturnScrollPending = true;
            return true;
        }

        // If the safe primitive refused due to fences/pending state, wait. No duplicate send.
        if (player.InAction || player.Movement.Moving || ItemUseEvidence.HasPending(server)
            || PacketManager.HasPendingAction(server))
            return true;

        BlockReturnToTraining($"[Return] Town return blocked; reason={_townReturnReason}; ordinary Return Scroll could not be used safely.");
        ClearTownReturnState();
        return true;
    }



    private void ResetReturnState()
    {
        _terminalArrivalEvidence = null;
        _returnPreflightRetryAt = 0;
        _waitingForUnacknowledgedWalk = false;
        _unacknowledgedWalkReplanned = false;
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
        ClearTownReturnState();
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

