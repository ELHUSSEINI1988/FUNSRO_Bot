using System.Collections.Generic;
using System.Threading;
using System;
using System.Globalization;
using FunSro.Core.Network;
using FunSro.Core.Objects;

namespace FunSro.Core.Components.Scripting.Commands;

internal class MoveScriptCommand : IScriptCommand
{
    private Player _walkingPlayer;
    private object _walkingProxy;
    private int _movementSubmitted;
    #region Properties

    /// <summary>
    ///     Gets the name.
    /// </summary>
    /// <value>
    ///     The name.
    /// </value>
    public string Name => "move";

    /// <summary>
    ///     Gets a value indicating whether this instance is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if this instance is running; otherwise, <c>false</c>.
    /// </value>
    public bool IsBusy { get; private set; }

    /// <summary>
    ///     Gets or sets flag if you must dismount for teleporting.
    /// </summary>
    public static bool MustDismount { get; set; }

    /// <summary>
    ///     Gets the arguments.
    /// </summary>
    /// <value>
    ///     The arguments.
    /// </value>
    public Dictionary<string, string> Arguments =>
        new()
        {
            { "XSector", "The X sector of the region" },
            { "YSector", "The Y sector of the region" },
            { "XOffset", "The X offset inside the region" },
            { "YOffset", "The Y offset inside the region" },
            { "ZOffset", "The Z offset inside the region" },
        };

    #endregion Properties

    #region Methods

    /// <summary>
    ///     Executes this instance.
    /// </summary>
    /// <param name="arguments"></param>
    /// <returns>
    ///     A value indicating if the command has been executed successfully.
    /// </returns>
    public bool Execute(string[] arguments = null)
    {
        if (arguments == null || arguments.Length != Arguments.Count)
        {
            Log.Warn("[Script] Invalid move command: Position information missing / invalid format.");

            return false;
        }

        if (IsBusy)
            return false;

        try
        {
            IsBusy = true;
            var player = Game.Player;
            bool Current() => IsBusy && ScriptManager.Running && Game.Ready && ReferenceEquals(player, Game.Player) && !ScriptManager.Cancellation.IsCancellationRequested;
            if (!Current()) return false;
            var deadline = Environment.TickCount64 + 30000;
            while (player.InAction && Current() && Environment.TickCount64 < deadline) Thread.Sleep(100);
            if (!Current() || player.InAction) return false;

            // Strict walkback does not retry a move of unknown outcome. A new route requires an explicit restart.
            if (ScriptManager.ExperimentalMovementCompatibility || ScriptManager.RequireConfirmedWaypoints || PlayerConfig.Get("FunSro.Training.RequireServerWaypointEvidence", false)) return ExecuteConfirmedMove(arguments);

            const int retryAttempts = 5;
            var stepRetryCounter = 0;

            while (!ExecuteMove(arguments))
            {
                if (!Current())
                    return false;

                if (stepRetryCounter++ >= retryAttempts)
                {
                    Log.Warn(
                        "[Script] The move command failed due to an unknown reason! Please check the walk script."
                    );

                    return false;
                }

                Log.Debug($"[Script] Retry this step {stepRetryCounter}/{retryAttempts}...");

                //Wait until executing the next step so the server can get its shit done so most likely the next step will not fail.
                if (ScriptManager.Cancellation.WaitHandle.WaitOne(1000)) return false;
            }

            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    ///     Executes the movement.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    private bool ExecuteMove(IReadOnlyList<string> arguments)
    {
        if (
            !float.TryParse(arguments[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var xOffset)
            || !float.TryParse(arguments[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var yOffset)
            || !float.TryParse(arguments[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var zOffset)
            || !byte.TryParse(arguments[3], out var xSector)
            || !byte.TryParse(arguments[4], out var ySector)
            || !float.IsFinite(xOffset) || !float.IsFinite(yOffset) || !float.IsFinite(zOffset)
        )
        {
            IsBusy = false;

            return false; //Invalid format
        }

        Position previousPosition = Game.Player.Position;
        Position pos = new(xSector, ySector, xOffset, yOffset, zOffset);
        var distance = pos.DistanceTo(previousPosition);
        if (!double.IsFinite(distance) || distance > 100)
        {
            Log.Warn("[Script] Target waypoint invalid or too far away; no movement preparation performed.");
            IsBusy = false; return false;
        }

        if (PlayerConfig.Get("FunSro.Training.checkUseSpeedDrug", true))
        {
            if (
                !Game.Player.HasActiveVehicle
                && !Game.Player.InAction
                && Game.Player.State.ActiveBuffs.FindIndex(p => p.Record.Params.Contains(1752396901)) < 0
            )
            {
                var item = Game.Player.Inventory.GetItem(
                    new TypeIdFilter(3, 3, 13, 1),
                    p => p.Record.Desc1.Contains("_SPEED_")
                );
                item?.Use();
            }
        }

        if (PlayerConfig.Get("FunSro.Training.checkUseMount", true))
        {
            if (
                !Game.Player.HasActiveVehicle
                && !Game.Player.InAction
                && !(
                    ScriptManager.Running
                    && ScriptManager.File == PlayerConfig.Get("FunSro.Lure.SelectedScriptPath", string.Empty)
                )
            )
            {
                Game.Player.SummonFellow();

                var fellow = Game.Player.Fellow;

                if (fellow != null)
                {
                    fellow.CastSkill("P2SKILL_SPECIAL_SP_GET_A"); //SP Recall

                    double distanceToFellow = previousPosition.DistanceTo(fellow.Position);
                    if (distanceToFellow <= 5.0)
                    {
                        fellow.Mount();
                    }
                    else
                        Log.Debug($"Can't mount fellow pet because it's {distanceToFellow}m away");
                }
            }

            if (!Game.Player.HasActiveVehicle && !Game.Player.IsInDungeon && !Game.Player.InAction)
                Game.Player.SummonVehicle();
        }

        //Check if the new position is nearby a cave entrance.
        //If so dismount the vehicle
        //TODO: Find out how to get the ingame positions of ground teleporters like dw cave...

        Log.Debug($"[Script] Move to position {pos.Region}({pos.Region.X},{pos.Region.Y}) X={pos.X}, Y={pos.Y}");

        bool posResult = Game.Player.MoveTo(pos, true, ScriptManager.Cancellation);
        if (!IsBusy || !ScriptManager.Running || !Game.Ready || ScriptManager.Cancellation.IsCancellationRequested) return false;

        if (MustDismount)
        {
            MustDismount = false;
            Game.Player.Vehicle.Dismount();
            bool previousPositionResult = Game.Player.MoveTo(previousPosition, true, ScriptManager.Cancellation);
            return previousPositionResult;
        }
        else
            return posResult && Game.Player.Position.DistanceTo(pos) <= 5;
    }

    private bool ExecuteConfirmedMove(IReadOnlyList<string> arguments)
    {
        if (!float.TryParse(arguments[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !float.TryParse(arguments[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !float.TryParse(arguments[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
            || !byte.TryParse(arguments[3], out var sx) || !byte.TryParse(arguments[4], out var sy)
            || !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        { Log.Warn("[Walk] InvalidCoordinates; no input sent."); return false; }
        var player = Game.Player; var proxy = Kernel.Proxy;
        var connection = proxy?.Server;
        var run = ScriptManager.RecoverObstacle == null ? null : Kernel.Bot?.TokenSource;
        var target = new Position(sx, sy, x, y, z);
        var start = player.Position;
        var confirmedStart = WaypointPositions.Read(player, proxy);
        var confirmedSource = WaypointPositions.CanRecover(confirmedStart, proxy, Environment.TickCount64,
            Game.Ready && ScriptManager.Running, !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy));
        if (ScriptManager.RequireServerArrival && !confirmedSource)
        {
            ScriptManager.LastMovementFailure = "RecoverySourceUnavailable";
            return false;
        }
        bool? Recover()
        {
            if (!IsBusy || !ScriptManager.Running || ScriptManager.Cancellation.IsCancellationRequested) return null;
            var result = ScriptManager.RecoverObstacle?.Invoke(target, ScriptManager.Cancellation);
            if (result.HasValue) ScriptManager.LastMovementFailure = result.Value ? null : "LocalObstacleRecoveryFailed";
            return result;
        }
        if (confirmedSource) start = confirmedStart.Position;
        if (!double.IsFinite(start.DistanceTo(target)) || start.DistanceTo(target) > 100 || player.HasActiveVehicle || player.Movement.Moving)
        { Log.Warn($"[Walk] WaypointTooFarMountedOrAlreadyMoving; distance={start.DistanceTo(target):0.###}; mounted={player.HasActiveVehicle}; moving={player.Movement.Moving}; no input sent."); return false; }
        if (start.DistanceTo(target) > .01 && (!start.TryGetNavMeshTransform(out var actualTransform)
            || !target.TryGetNavMeshTransform(out var targetTransform)
            || !FunSro.NavMeshApi.NavMeshManager.Raycast(new(actualTransform), new(targetTransform), FunSro.NavMeshApi.NavMeshRaycastType.Move)))
        {
            var recovery = Recover();
            if (recovery.HasValue) return recovery.Value;
            ScriptManager.LastMovementFailure = ScriptManager.ExperimentalMovementCompatibility ? "EstimatedSegmentBlocked" : "ActualSourceBlocked";
            Log.Warn("[Walk] NavMesh segment blocked; route halted before command; no estimated-source recovery."); return false;
        }
        bool Current() => IsBusy && ScriptManager.Running && Game.Ready && ReferenceEquals(player, Game.Player)
            && ReferenceEquals(proxy, Kernel.Proxy) && !ScriptManager.Cancellation.IsCancellationRequested
            && connection?.IsConnected == true && ReferenceEquals(connection, proxy.Server)
            && (run == null || (Kernel.Bot?.Running == true && ReferenceEquals(run, Kernel.Bot.TokenSource)
                && !run.IsCancellationRequested))
            && !ScriptManager.CompatibilityExpired
            && player.Teleportation == null;
        var baseline = WaypointPositions.Read(player, proxy)?.Sequence ?? 0;
        var acceptedBaseline = WaypointPositions.ReadDestination(player, proxy)?.Sequence ?? 0;
        // Strict routing cannot advance on the interpolated position: CheckMovement
        // assigns the destination locally when its predicted duration expires.
        using var trace = WaypointPositions.BeginTrace(player, proxy, target,
            PlayerConfig.Get("FunSro.Training.TraceMovement", false));
        var started = Environment.TickCount64;
        var progress = new WaypointProgress(start, target, baseline, started);
        Log.Notify($"[Walk] Waypoint requested line={ScriptManager.CurrentLineIndex + 1}; from={start.X:0.0},{start.Y:0.0}; to={target.X:0.0},{target.Y:0.0}");
        if (!Current()) return false;
        if (ScriptManager.RequireServerArrival && (player.InAction || PacketManager.HasPendingAction(connection)
            || ItemUseEvidence.HasPending(connection) || WaypointPositions.Read(player, proxy)?.Sequence != confirmedStart.Sequence
            || !WaypointPositions.CanRecover(confirmedStart, proxy, Environment.TickCount64, true,
                !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy))))
        {
            ScriptManager.LastMovementFailure = "RecoverySourceChanged";
            return false;
        }
        if (!player.MoveTo(target, false, ScriptManager.Cancellation))
        {
            ScriptManager.LastMovementFailure = "MoveNotAcknowledged";
            WaypointPositions.Snapshot(player, proxy, connection, "MoveNotAcknowledged", "Stop the route without resubmitting");
            Log.Warn("[Walk] MoveNotAcknowledged; no blind retry.");
            return false;
        }
        var accepted = WaypointPositions.ReadDestination(player, proxy);
        bool matchingAcceptance = accepted != null && accepted.Sequence > acceptedBaseline
            && accepted.Position.Region.Id == target.Region.Id && accepted.Position.DistanceTo(target) <= 3;
        if (!Current()) return false;
        if (!matchingAcceptance)
        {
            ScriptManager.LastMovementFailure = "MatchingDestinationMissing";
            Log.Warn("[Walk] Matching destination acceptance missing; no retry.");
            return false;
        }
        _walkingPlayer = player; _walkingProxy = proxy;
        Interlocked.Exchange(ref _movementSubmitted, 1);
        bool nativeProgress = WaypointProgress.UseNativeProgress(ScriptManager.RequireConfirmedWaypoints,
            ScriptManager.ExperimentalMovementCompatibility, ScriptManager.RequireServerArrival
                || PlayerConfig.Get("FunSro.Training.RequireServerWaypointEvidence", false));
        while (true)
        {
            var destination = WaypointPositions.ReadDestination(player, proxy);
            var observed = WaypointPositions.Read(player, proxy);
            bool redirected = destination?.Sequence != accepted.Sequence
                || (player.Movement.HasDestination && player.Movement.Destination.DistanceTo(target) > 3);
            var observedStop = ScriptManager.RequireServerArrival && WaypointPositions.IsStoppedAfterMove(observed, accepted,
                destination, proxy, Environment.TickCount64, Current(), player.Movement.Moving);
            var state = nativeProgress
                ? progress.ObserveCompatibility(Environment.TickCount64, player.Position, observed,
                    proxy, player.Movement.Moving, Current(), redirected, matchingAcceptance)
                : progress.Observe(Environment.TickCount64,
                    ScriptManager.RequireServerArrival && !observedStop ? null : observed,
                    player.Movement.Moving, Current(), redirected);
            if (state == "Waiting" && observedStop && observed.Position.DistanceTo(target) > 3)
                state = "ServerPositionCorrection";
            if (state == "EstimatedStepComplete")
            {
                Interlocked.Exchange(ref _movementSubmitted, 0); _walkingPlayer = null; _walkingProxy = null;
                Log.Warn($"[Walk] Native step estimated line={ScriptManager.CurrentLineIndex + 1}; evidence=EstimatedPosition; physical arrival UNVERIFIED.");
                return true;
            }
            if (state == "Arrived") { Interlocked.Exchange(ref _movementSubmitted,0); _walkingPlayer=null; _walkingProxy=null; Log.Notify($"[Walk] Waypoint confirmed line={ScriptManager.CurrentLineIndex + 1}; elapsedMs={Environment.TickCount64 - started}; server position verified."); return true; }
            if (state != "Waiting")
            {
                if (state == "MovementRedirected")
                {
                    Interlocked.Exchange(ref _movementSubmitted, 0);
                    _walkingPlayer = null; _walkingProxy = null;
                }
                if (state == "ServerPositionCorrection" && ScriptManager.RecoverObstacle != null)
                {
                    // A correction invalidates dead reckoning for this leg. Do not
                    // manufacture a second movement to the interpolated position.
                    Interlocked.Exchange(ref _movementSubmitted, 0);
                    _walkingPlayer = null; _walkingProxy = null;
                    Log.Notify($"[Walk] Position corrected; acceptedSeq={accepted.Sequence}; sourceSeq={observed?.Sequence}; awaiting stopped position.");
                    var deadline = Environment.TickCount64 + 5000;
                    while (Current() && Environment.TickCount64 < deadline)
                    {
                        var latest = WaypointPositions.ReadDestination(player, proxy);
                        var stoppedPosition = WaypointPositions.Read(player, proxy);
                        if (latest?.Sequence != accepted.Sequence)
                        {
                            ScriptManager.LastMovementFailure = "CorrectionMovementSuperseded";
                            return false;
                        }
                        if (WaypointPositions.IsStoppedAfterMove(stoppedPosition, accepted, latest, proxy,
                            Environment.TickCount64, Current(), player.Movement.Moving)
                            && (stoppedPosition.Position.Region.Id == start.Region.Id || stoppedPosition.Position.Region.Id == target.Region.Id))
                        {
                            ScriptManager.LastCorrectedWalk = new(player, connection, run, accepted, stoppedPosition);
                            ScriptManager.LastMovementFailure = "ServerPositionCorrection";
                            Log.Notify($"[Walk] Confirmed stopped correction at {stoppedPosition.Position.X:0.0},{stoppedPosition.Position.Y:0.0}; seq={stoppedPosition.Sequence}.");
                            return false;
                        }
                        if (ScriptManager.Cancellation.WaitHandle.WaitOne(50)) return false;
                    }
                    ScriptManager.LastMovementFailure = Current() ? "CorrectionStopUnconfirmed" : "Interrupted";
                    return false;
                }
                var stopped = WaypointPositions.Read(player, proxy);
                state = WaypointProgress.ClassifyFailure(state, stopped, baseline, Environment.TickCount64);
                if (state is "ServerPositionCorrection" or "NoObservedServerProgress"
                    && stopped?.Sequence > accepted.Sequence
                    && WaypointPositions.CanRecover(stopped, proxy, Environment.TickCount64, Current(), !player.Movement.Moving, accepted))
                {
                    Interlocked.Exchange(ref _movementSubmitted, 0);
                    _walkingPlayer = null; _walkingProxy = null;
                    var recovery = Recover();
                    if (recovery.HasValue) return recovery.Value;
                }
                ScriptManager.LastMovementFailure = state;
                WaypointPositions.Snapshot(player, proxy, connection, state, "Stop the route without resubmitting");
                Log.Warn($"[Walk] {state}; line={ScriptManager.CurrentLineIndex + 1}; elapsedMs={Environment.TickCount64 - started}; route halted; no retry.");
                return false;
            }
            if (ScriptManager.Cancellation.WaitHandle.WaitOne(nativeProgress ? 25 : 100)) return false;
        }
    }

    public void Stop()
    {
        IsBusy = false;
        if (Interlocked.Exchange(ref _movementSubmitted, 0) == 0) return;
        var player = _walkingPlayer; var proxy = _walkingProxy;
        _walkingPlayer = null; _walkingProxy = null;
        if (player == null || !Game.Ready || !ReferenceEquals(player, Game.Player)
            || !ReferenceEquals(proxy, Kernel.Proxy) || player.Teleportation != null || !player.Movement.Moving) return;
        // Existing native movement command to the current engine position; no new opcode or retry.
        var stopped = player.MoveTo(player.Position, false, CancellationToken.None);
        Log.Notify("[Walk] Stop current-position request acknowledged=" + stopped + "; evidence=NativeEngineState.");
    }

    #endregion Methods
}
