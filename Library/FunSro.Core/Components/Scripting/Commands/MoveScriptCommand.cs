using System.Collections.Generic;
using System.Threading;
using System;
using System.Globalization;
using FunSro.Core.Network;
using FunSro.Core.Objects;

namespace FunSro.Core.Components.Scripting.Commands;

internal class MoveScriptCommand : IScriptCommand
{
    // Probe/reflection contract: RouteStabilityProbe and LoginRecoveryProbe read these fields.
    private Player _walkingPlayer;
    private object _walkingProxy;
    private int _movementSubmitted;

    // Bounded wait for authoritative settlement after a region-changing step completes on the
    // engine estimate. A timeout is a failure, never server completion; no second command is sent.
    private const int RegionSettlementWaitMs = 4000;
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
    ///     Gets a value indicating whether this script run must stay on foot. Set by the
    ///     <c>dismount</c> script command and whenever a route releases a vehicle, so the
    ///     automatic mount summon cannot convert a walking route back into a mounted one.
    /// </summary>
    public static bool SummonSuppressed { get; internal set; }

    /// <summary>
    ///     Clears per-run movement state. Called once by <see cref="ScriptManager" /> before a new run.
    /// </summary>
    public static void ResetScriptState()
    {
        MustDismount = false;
        SummonSuppressed = false;
    }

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
            if (!IsCurrent(player)) return false;

            // A previous action may still own the character. Wait boundedly; never submit through it.
            var deadline = Environment.TickCount64 + 30000;
            while (player.InAction && IsCurrent(player) && Environment.TickCount64 < deadline) Thread.Sleep(100);
            if (!IsCurrent(player) || player.InAction) return false;

            // One command == one confirmed movement. There is deliberately no retry loop:
            // a move of unknown outcome must stop the route instead of being re-sent.
            return ExecuteMove(arguments);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    ///     Executes the movement. Parsing is shared with the historical reflection-based probes.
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

        var player = Game.Player;
        if (player == null || !IsCurrent(player))
        {
            IsBusy = false;

            return false;
        }

        Position previousPosition = player.Position;
        Position pos = new(xSector, ySector, xOffset, yOffset, zOffset);
        var distance = pos.DistanceTo(previousPosition);
        if (!double.IsFinite(distance) || distance > 100)
        {
            var sample = WaypointPositions.Read(player, Kernel.Proxy);
            Log.Warn($"[Script] Target waypoint invalid or too far away; no movement preparation performed. "
                + $"source={previousPosition.Region.Id}/{previousPosition.X:0.###},{previousPosition.Y:0.###},{previousPosition.ZOffset:0.###}; "
                + $"target={pos.Region.Id}/{pos.X:0.###},{pos.Y:0.###},{pos.ZOffset:0.###}; distance={distance:0.###}m; "
                + $"lastServer={sample?.Origin ?? "none"}/{sample?.Position.Region.Id}/{sample?.Position.X:0.###},{sample?.Position.Y:0.###},{sample?.Position.ZOffset:0.###}.");
            IsBusy = false;

            return false;
        }

        // Native teleport notice: release the vehicle once and continue the same waypoint on foot.
        if (MustDismount && !TryReleaseVehicle(player, "TeleportRequirement")) return false;

        var strictWalking = StrictWalking();
        // A TownConnector leg is a native-progress walking leg, but it stays on foot. Foot-only
        // is a separate guarantee from server-evidence-only: removing the strict gate must not
        // let the legacy mount preparation convert an Alexandria town approach into a ride.
        var footOnly = RequiresFootOnly(strictWalking,
            ScriptManager.TownConnectorStep || ScriptManager.WorldWalkOnFoot, SummonSuppressed);
        if (footOnly && player.HasActiveVehicle
            && !TryReleaseVehicle(player, ScriptManager.TownConnectorStep ? "TownConnector" : "StrictWalking")) return false;

        // Speed drug / mount preparation is a legacy script preference. It is skipped when the
        // step asked to stay on foot, and it never gates the movement admission below.
        if (!footOnly) PrepareOnFoot(player, previousPosition);

        if (!IsCurrent(player)) return false;

        // Preparation may have mounted the character (or a delayed summon may land now).
        if (player.HasActiveVehicle)
            return !ScriptManager.WorldWalkOnFoot && ExecuteVehicleMove(player, pos, distance);

        return ExecuteWalkingMove(player, Kernel.Proxy, Kernel.Proxy?.Server, pos, strictWalking);
    }

    private static bool StrictWalking()
        => ScriptManager.RequireConfirmedWaypoints
            || PlayerConfig.Get("FunSro.Training.RequireServerWaypointEvidence", false);

    internal static string NavMeshPreflightFailureReason(
        bool sourceResolved,
        bool targetResolved,
        bool raycastReached,
        bool hasHit)
    {
        if (!sourceResolved) return "SourceTransformUnavailable";
        if (!targetResolved) return "TargetTransformUnavailable";
        if (raycastReached) return "None";

        return hasHit ? "RaycastCollision" : "RaycastRejectedWithoutHit";
    }

    /// <summary>
    ///     Pure production rule for foot-only movement. Exposed so the TownConnector mount
    ///     guard can be regression-tested without a live game. Kept separate from
    ///     <see cref="StrictWalking" /> because connector legs use fenced native progress but
    ///     must never become mounted town approaches.
    /// </summary>
    internal static bool RequiresFootOnly(bool strictWalking, bool townConnectorStep, bool summonSuppressed)
        => strictWalking || townConnectorStep || summonSuppressed;

    /// <summary>
    ///     Legacy mount/speed-drug preparation. Never sends a movement command.
    /// </summary>
    private static void PrepareOnFoot(Player player, Position previousPosition)
    {
        if (PlayerConfig.Get("FunSro.Training.checkUseSpeedDrug", true))
        {
            if (
                player.Inventory != null
                && !player.HasActiveVehicle
                && !player.InAction
                && player.State.ActiveBuffs.FindIndex(p => p.Record.Params.Contains(1752396901)) < 0
            )
            {
                var item = player.Inventory.GetItem(
                    new TypeIdFilter(3, 3, 13, 1),
                    p => p.Record.Desc1.Contains("_SPEED_")
                );
                item?.Use();
            }
        }

        if (PlayerConfig.Get("FunSro.Training.checkUseMount", true))
        {
            if (
                !player.HasActiveVehicle
                && !player.InAction
                && !(
                    ScriptManager.Running
                    && ScriptManager.File == PlayerConfig.Get("FunSro.Lure.SelectedScriptPath", string.Empty)
                )
            )
            {
                player.SummonFellow();

                var fellow = player.Fellow;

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

            if (!player.HasActiveVehicle && !player.IsInDungeon && !player.InAction) player.SummonVehicle();
        }
    }

    /// <summary>
    ///     One bounded native dismount. It never re-sends a movement command.
    /// </summary>
    private bool TryReleaseVehicle(Player player, string reason)
    {
        MustDismount = false;
        SummonSuppressed = true;
        if (!player.HasActiveVehicle) return true;

        Log.Notify($"[Script] Releasing vehicle before movement; reason={reason}.");
        player.Vehicle?.Dismount();

        var deadline = Environment.TickCount64 + 5000;
        while (IsCurrent(player) && Environment.TickCount64 < deadline)
        {
            if (!player.HasActiveVehicle)
            {
                Log.Notify("[Script] Vehicle released; evidence=NativeMountState.");

                return true;
            }

            if (ScriptManager.Cancellation.WaitHandle.WaitOne(100)) return false;
        }

        ScriptManager.LastMovementFailure = "DismountUnconfirmed";
        WaypointPositions.Snapshot(player, Kernel.Proxy, Kernel.Proxy?.Server, "DismountUnconfirmed",
            "Stop the route without resubmitting");
        Log.Warn("[Script] Dismount not confirmed; route halted before movement; no input sent.");

        return false;
    }

    /// <summary>
    ///     Mounted movement: one native 0x70C5 request guarded by the same admission as walking.
    /// </summary>
    private bool ExecuteVehicleMove(Player player, Position target, double distance)
    {
        var connection = Kernel.Proxy?.Server;
        if (!WaitForAdmission(player, connection))
        {
            ScriptManager.LastMovementFailure = "VehicleMovementNotAdmitted";
            Log.Warn($"[Walk] Mounted movement not admitted; itemUse={ItemUseEvidence.BlocksTrainingMovement(connection)}; "
                + $"pendingAction={PacketManager.HasPendingAction(connection)}; "
                + $"openMovement={PacketManager.HasOpenTrainingMovement(connection)}; moving={player.Movement.Moving}; no input sent.");

            return false;
        }

        Log.Debug($"[Script] Move (mounted) to position {target.Region}({target.Region.X},{target.Region.Y}) X={target.X}, Y={target.Y}");

        var moved = player.MoveTo(target, true, ScriptManager.Cancellation, "Script");
        if (!IsCurrent(player)) return false;

        var remaining = player.Position.DistanceTo(target);
        if (!moved || !double.IsFinite(remaining) || remaining > 5)
        {
            ScriptManager.LastMovementFailure = "MountedMoveNotConfirmed";
            Log.Warn($"[Walk] MountedMoveNotConfirmed; acknowledged={moved}; distance={remaining:0.###}; no retry.");

            return false;
        }

        return true;
    }

    /// <summary>
    ///     Bounded wait for a clean movement admission (no unresolved item use, action or movement).
    ///     It never sends anything; a stuck admission halts the route instead of overlapping commands.
    /// </summary>
    private bool WaitForAdmission(Player player, Server connection)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (IsCurrent(player))
        {
            if (!ItemUseEvidence.BlocksTrainingMovement(connection) && !PacketManager.HasPendingAction(connection)
                && !PacketManager.HasOpenTrainingMovement(connection)
                && !player.Movement.Moving && !player.InAction && player.Teleportation == null)
                return true;

            if (Environment.TickCount64 >= deadline) return false;
            if (ScriptManager.Cancellation.WaitHandle.WaitOne(100)) return false;
        }

        return false;
    }

    /// <summary>
    ///     Walking movement: exactly one admitted 0x7021 request whose acceptance is matched to the
    ///     requested destination, then bounded observation of the outcome.
    /// </summary>
    private bool ExecuteWalkingMove(Player player, Proxy proxy, Server connection, Position target, bool strictWalking)
    {
        var run = ScriptManager.RecoverObstacle == null && !ScriptManager.TownConnectorStep
            && !ScriptManager.WorldWalkOnFoot ? null : Kernel.Bot?.TokenSource;
        var start = player.Position;
        var confirmedStart = WaypointPositions.Read(player, proxy);
        bool SourceStillTrusted()
        {
            var accepted = WaypointPositions.ReadDestination(player, proxy);
            var now = Environment.TickCount64;
            return WaypointPositions.CanRecover(confirmedStart, proxy, now, Game.Ready && ScriptManager.Running,
                    !player.Movement.Moving, accepted)
                || (ScriptManager.RequireServerArrival && accepted != null
                    && WaypointPositions.IsScriptArrivalCorrection(confirmedStart, accepted, accepted.Position,
                        proxy, now, !player.Movement.Moving));
        }
        var confirmedSource = SourceStillTrusted();
        var trustedTownSpawn = ScriptManager.RequireServerArrival && confirmedStart is { Origin: "CharacterSpawnSource" }
            && ReferenceEquals(confirmedStart.Session, proxy) && !player.Movement.Moving
            && WaypointPositions.ReadDestination(player, proxy) == null
            && start.Region.Id == confirmedStart.Position.Region.Id && start.DistanceTo(confirmedStart.Position) <= 1
            && Math.Abs(start.ZOffset - confirmedStart.Position.ZOffset) <= 1;
        confirmedSource |= trustedTownSpawn;
        if (ScriptManager.RequireServerArrival && !confirmedSource)
        {
            ScriptManager.LastMovementFailure = "RecoverySourceUnavailable";
            var prior = WaypointPositions.ReadMove(player, proxy, connection);
            var acceptedDestination = WaypointPositions.ReadDestination(player, proxy);
            var now = Environment.TickCount64;
            Log.Warn($"[Walk] RecoverySourceUnavailable; run={ScriptManager.ExecutionGeneration}; line={ScriptManager.CurrentLineIndex + 1}; "
                + $"connection={(connection == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(connection))}; "
                + $"uid={player.UniqueId}; region={start.Region.Id}; priorGeneration={prior?.Generation}; priorOwner={prior?.Kind}; "
                + $"mounted={player.HasActiveVehicle}; summonSuppressed={SummonSuppressed}; moving={player.Movement.Moving}; "
                + $"sample={confirmedStart?.Origin}#{confirmedStart?.Sequence}; sampleAgeMs={now - confirmedStart?.Tick}; "
                + $"acceptedDestination={acceptedDestination?.Sequence}; tick={now}; no movement sent.");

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

        if (!WaitForAdmission(player, connection))
        {
            ScriptManager.LastMovementFailure = "MovementNotAdmitted";
            WaypointPositions.Snapshot(player, proxy, connection, "MovementNotAdmitted", "Stop the route without resubmitting");
            Log.Warn($"[Walk] Movement not admitted; itemUse={ItemUseEvidence.BlocksTrainingMovement(connection)}; "
                + $"pendingAction={PacketManager.HasPendingAction(connection)}; "
                + $"openMovement={PacketManager.HasOpenTrainingMovement(connection)}; moving={player.Movement.Moving}; no input sent.");

            return false;
        }

        if (player.HasActiveVehicle)
            return !ScriptManager.WorldWalkOnFoot && ExecuteVehicleMove(player, target, start.DistanceTo(target));

        if (!double.IsFinite(start.DistanceTo(target)) || start.DistanceTo(target) > 100 || player.Movement.Moving)
        {
            WaypointPositions.Snapshot(player, proxy, connection, "WaypointRejected", "Stop the route without resubmitting");
            ScriptManager.LastMovementFailure = "WaypointRejected";
            Log.Warn($"[Walk] WaypointTooFarMountedOrAlreadyMoving; distance={start.DistanceTo(target):0.###}; mounted={player.HasActiveVehicle}; moving={player.Movement.Moving}; no input sent.");

            return false;
        }

        // A fresh spawn may already be on the script waypoint. There is no
        // movement to confirm when the server has already supplied that position.
        if (ScriptManager.RequireServerArrival && confirmedSource && start.Region.Id == target.Region.Id
            && start.DistanceTo(target) <= .25 && Math.Abs(start.ZOffset - target.ZOffset) <= 1)
            return true;

        // Static obstacle preflight belongs to the validated walkback/town path only. Plain route
        // scripts keep the native server path calculation and are fenced by the matched acceptance.
        if ((strictWalking || ScriptManager.ValidatedRoute) && start.DistanceTo(target) > .01)
        {
            var sourceResolved = start.TryGetNavMeshTransform(out var actualTransform);
            var targetResolved = target.TryGetNavMeshTransform(out var targetTransform);
            FunSro.NavMeshApi.NavMeshRaycastHit hit = null;
            var raycastReached = sourceResolved && targetResolved
                && FunSro.NavMeshApi.NavMeshManager.Raycast(new(actualTransform), new(targetTransform),
                    FunSro.NavMeshApi.NavMeshRaycastType.Move, out hit);
            if (!(sourceResolved && targetResolved && raycastReached))
            {
                var recovery = Recover();
                if (recovery.HasValue) return recovery.Value;
                ScriptManager.LastMovementFailure = ScriptManager.ExperimentalMovementCompatibility ? "EstimatedSegmentBlocked" : "ActualSourceBlocked";
                var cause = NavMeshPreflightFailureReason(sourceResolved, targetResolved, raycastReached, hit != null);
                var hitText = hit == null ? "none"
                    : $"{hit.Region}/{hit.World.X:0.###},{hit.World.Y:0.###},{hit.World.Z:0.###}";
                var sourceBasis = confirmedSource ? confirmedStart?.Origin ?? "confirmed" : "current-position-unverified";
                Log.Warn($"[Walk] NavMesh preflight rejected movement; cause={cause}; line={ScriptManager.DisplayLineNumber(ScriptManager.CurrentLineIndex)}; "
                    + $"source={start.Region.Id}/{start.X:0.###},{start.Y:0.###},{start.ZOffset:0.###}; "
                    + $"target={target.Region.Id}/{target.X:0.###},{target.Y:0.###},{target.ZOffset:0.###}; "
                    + $"sourceTransform={sourceResolved}; targetTransform={targetResolved}; raycastReached={raycastReached}; "
                    + $"hit={hitText}; sourceBasis={sourceBasis}; uid={player.UniqueId}; "
                    + $"region={start.Region.Id}->{target.Region.Id}; no movement sent.");

                return false;
            }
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
            || ItemUseEvidence.BlocksTrainingMovement(connection) || WaypointPositions.Read(player, proxy)?.Sequence != confirmedStart.Sequence
            || (trustedTownSpawn ? player.Movement.Moving || WaypointPositions.ReadDestination(player, proxy) != null
                : !SourceStillTrusted())))
        {
            ScriptManager.LastMovementFailure = "RecoverySourceChanged";

            return false;
        }

        Log.Debug($"[Script] Move to position {target.Region}({target.Region.X},{target.Region.Y}) X={target.X}, Y={target.Y}");

        // Exactly one submission, with the destination-acceptance callback owning the admission.
        var previousMove = WaypointPositions.ReadMove(player, proxy, connection);
        if (!player.MoveTo(target, false, ScriptManager.Cancellation,
                ScriptManager.TownConnectorStep ? "TownConnector" : "Script", requireMatchedDestination: true))
        {
            if (!Current()) return false;
            var submitted = WaypointPositions.ReadMove(player, proxy, connection);
            if (submitted?.Generation == previousMove?.Generation || submitted?.MoveCallback != false)
            {
                ScriptManager.LastMovementFailure = "MovementNotAdmitted";
                return false;
            }

            // The callback budget has already expired. Observe only, with no additional send.
            var observeUntil = Environment.TickCount64 + 2000;
            while (Current() && Environment.TickCount64 < observeUntil
                && !WaypointPositions.ConfirmsMove(submitted, WaypointPositions.ReadDestination(player, proxy)))
            {
                if (ScriptManager.Cancellation.WaitHandle.WaitOne(25)) return false;
            }
            if (!Current()) return false;
            if (WaypointPositions.ReadMove(player, proxy, connection)?.Generation != submitted.Generation
                || !WaypointPositions.ConfirmsMove(submitted, WaypointPositions.ReadDestination(player, proxy)))
            {
                ScriptManager.LastMovementFailure = "MovementOutcomeUnknown";
                WaypointPositions.Snapshot(player, proxy, connection, "MovementOutcomeUnknown",
                    "Fence movement pending authoritative reconciliation", force: true);
                Log.Warn("[Walk] Movement outcome unknown; no next waypoint or retry.");
                return false;
            }
            WaypointPositions.ObserveLateScriptAcceptance(player, proxy, connection, submitted.Generation);
            Log.Notify("[Walk] Late matched B021 observed after callback timeout; acceptance only.");
        }

        var accepted = WaypointPositions.ReadDestination(player, proxy);
        bool matchingAcceptance = accepted != null && accepted.Sequence > acceptedBaseline
            && accepted.Position.Region.Id == target.Region.Id && accepted.Position.DistanceTo(target) <= 3;
        if (!Current()) return false;
        if (!matchingAcceptance)
        {
            ScriptManager.LastMovementFailure = "MatchingDestinationMissing";
            WaypointPositions.Snapshot(player, proxy, connection, "MatchingDestinationMissing", "Stop the route without resubmitting");
            Log.Warn("[Walk] Matching destination acceptance missing; no retry.");

            return false;
        }

        if (!ScriptManager.TownConnectorStep)
        {
            _walkingPlayer = player;
            _walkingProxy = proxy;
            Interlocked.Exchange(ref _movementSubmitted, 1);
        }

        // Plain routes advance on validated native movement state (labelled EstimatedStepComplete).
        // Validated walkback/town steps require packet-derived server evidence.
        bool nativeProgress = WaypointProgress.UseNativeProgress(ScriptManager.ValidatedRoute,
            ScriptManager.ExperimentalMovementCompatibility, strictWalking);
        if (nativeProgress && accepted.CommandSource is { } commandSource
            && commandSource.Position.DistanceTo(start) > 3)
        {
            var serverStart = commandSource.Position;
            var distance = serverStart.DistanceTo(target);
            if (!double.IsFinite(distance) || distance > 100
                || !serverStart.TryGetNavMeshTransform(out var sourceTransform)
                || !target.TryGetNavMeshTransform(out var destinationTransform)
                || !FunSro.NavMeshApi.NavMeshManager.Raycast(new(sourceTransform), new(destinationTransform),
                    FunSro.NavMeshApi.NavMeshRaycastType.Move))
            {
                ScriptManager.LastMovementFailure = "AuthoritativeSegmentBlocked";
                WaypointPositions.Snapshot(player, proxy, connection, "AuthoritativeSegmentBlocked",
                    "Stop accepted movement without submitting a new destination", force: true);
                return false;
            }

            progress = new WaypointProgress(serverStart, target, commandSource.Sequence, Environment.TickCount64);
            Log.Notify($"[Walk] Rebased matched movement on B021Source; divergence={serverStart.DistanceTo(start):0.0}m.");
        }
        // The authoritative command source is the only server fix for the leg start. Engine
        // estimates (player.Position) are never a server source. A region-changing leg cannot be
        // declared arrived on EstimatedStepComplete until settlement is seen in the target region.
        var legStartRegion = accepted.CommandSource?.Position.Region.Id ?? start.Region.Id;
        bool regionChanging = legStartRegion != target.Region.Id;
        long regionSettlementDeadline = 0;
        while (true)
        {
            var destination = WaypointPositions.ReadDestination(player, proxy);
            var observed = WaypointPositions.Read(player, proxy);
            bool redirected = destination?.Sequence != accepted.Sequence
                || (player.Movement.HasDestination && player.Movement.Destination.DistanceTo(target) > 3);
            var observedStop = WaypointPositions.IsStoppedAfterMove(observed, accepted,
                destination, proxy, Environment.TickCount64, Current(), player.Movement.Moving);
            var observedArrival = observedStop || (ScriptManager.RequireServerArrival && Current() && !redirected
                && WaypointPositions.IsScriptArrivalCorrection(observed, accepted, target,
                    proxy, Environment.TickCount64, !player.Movement.Moving));
        var state = nativeProgress
            ? progress.ObserveCompatibility(Environment.TickCount64, player.Position, observed, accepted,
                proxy, player.Movement.Moving, Current(), redirected, matchingAcceptance)
            : progress.Observe(Environment.TickCount64,
                ScriptManager.RequireServerArrival && !observedArrival ? null : observed,
                player.Movement.Moving, Current(), redirected);
            if (state == "Waiting" && observedStop
                && (observed.Position.Region.Id != target.Region.Id || observed.Position.DistanceTo(target) > 3))
                state = "ServerPositionCorrection";
            if (state == "EstimatedStepComplete")
            {
                if (regionChanging)
                {
                    // Wait, within a bounded window, for fresh authoritative settlement in the
                    // target region. No new command is submitted and the movement fence stays
                    // owned by this step, so Manual Stop/session replacement can still cancel it.
                    if (regionSettlementDeadline == 0)
                        regionSettlementDeadline = Environment.TickCount64 + RegionSettlementWaitMs;
                    if (WaypointProgress.RegionSettlementObserved(observed, accepted, destination,
                            target, proxy, Environment.TickCount64, Current(), player.Movement.Moving,
                            ScriptManager.RequireServerArrival))
                    {
                        Interlocked.Exchange(ref _movementSubmitted, 0);
                        _walkingPlayer = null; _walkingProxy = null;
                        Log.Notify($"[Walk] Region transition settled line={ScriptManager.CurrentLineIndex + 1}; "
                            + $"evidence=ServerPosition; region={observed?.Position.Region.Id}; "
                            + $"sample={observed?.Origin}#{observed?.Sequence}.");

                        return true;
                    }
                    if (Current() && Environment.TickCount64 < regionSettlementDeadline)
                    {
                        if (ScriptManager.Cancellation.WaitHandle.WaitOne(25)) return false;
                        continue;
                    }
                    Interlocked.Exchange(ref _movementSubmitted, 0);
                    _walkingPlayer = null; _walkingProxy = null;
                    ScriptManager.LastMovementFailure = "RegionTransitionUnsettled";
                    var last = WaypointPositions.Read(player, proxy);
                    WaypointPositions.Snapshot(player, proxy, connection, "RegionTransitionUnsettled",
                        "Stop the route without resubmitting");
                    Log.Warn($"[Walk] RegionTransitionUnsettled; line={ScriptManager.CurrentLineIndex + 1}; "
                        + $"sourceRegion={legStartRegion}; targetRegion={target.Region.Id}; "
                        + $"engineRegion={player.Position.Region.Id}; "
                        + $"lastServer={last?.Origin}#{last?.Sequence}:{last?.Position.Region.Id}; "
                        + $"no fresh B023StopPosition/3028Source in target region within {RegionSettlementWaitMs}ms; "
                        + $"route halted; no retry.");

                    return false;
                }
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

    private bool IsCurrent(Player player)
        => IsBusy && ScriptManager.Running && Game.Ready && ReferenceEquals(player, Game.Player)
            && !ScriptManager.Cancellation.IsCancellationRequested;

    #endregion Methods
}
