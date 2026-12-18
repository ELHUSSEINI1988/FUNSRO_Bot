using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FunSro.Core.Objects;

namespace FunSro.Core.Components;

// Packet-derived positions only. Never read the interpolated entity position as server evidence.
public static class WaypointPositions
{
    public sealed record Sample(long Sequence, long Tick, Position Position, object Session)
    {
        public string Origin { get; init; } = "Unspecified";
        public Sample CommandSource { get; init; }
    }
    public static bool CanRecover(Sample sample, object session, long now, bool current, bool stopped, Sample destination = null)
        => current && stopped && sample != null && ReferenceEquals(sample.Session, session)
        && sample.Origin == "B023StopPosition" && sample.Tick <= now && now - sample.Tick <= 3000
        && (destination == null || !ReferenceEquals(destination.Session, session) || destination.Sequence <= sample.Sequence)
        && float.IsFinite(sample.Position.X) && float.IsFinite(sample.Position.Y) && float.IsFinite(sample.Position.ZOffset);

    public static bool IsStoppedAfterMove(Sample stopped, Sample accepted, Sample latestDestination,
        object session, long now, bool current, bool moving)
        => accepted?.Origin == "B021DestinationAccepted" && ReferenceEquals(accepted.Session, session)
        && latestDestination?.Sequence == accepted.Sequence && ReferenceEquals(latestDestination.Session, session)
        && CanRecover(stopped, session, now, current, !moving, latestDestination)
        && stopped.Sequence > accepted.Sequence;

    internal static bool IsScriptArrivalCorrection(Sample sample, Sample accepted, Position target,
        object session, long now, bool stationary)
        => stationary && sample?.Origin == "3028Source" && accepted?.Origin == "B021DestinationAccepted"
        && ReferenceEquals(sample.Session, session) && ReferenceEquals(accepted.Session, session)
        && sample.Sequence > accepted.Sequence && sample.Tick >= accepted.Tick && sample.Tick <= now
        && now - sample.Tick <= 3000 && sample.Position.Region.Id == target.Region.Id
        && float.IsFinite(sample.Position.ZOffset) && sample.Position.DistanceTo(target) <= .75;
    public sealed record MoveAttempt(long Generation, long Tick, object Session, object Connection, string Kind,
        uint TargetId, Position EngineStart, Position Goal, Sample Start, long Baseline, bool? MoveCallback, ushort Opcode);

    private sealed class State
    {
        public Sample Last, Destination;
        public readonly List<Sample> Traversed = new(12);
        public MoveAttempt Move;
        public long RetiredScriptMove;
        public long Sequence, Generation, LastSnapshot;
        public Position? Target;
        public object TraceSession;
        public long TraceUntil;
        public int TraceCount, SnapshotCount;
    }
    private static readonly ConditionalWeakTable<Player, State> States = new();

    internal static long BeginMove(Player player, object session, object connection, Position goal, string kind, ushort opcode = 0x7021)
    {
        var state = States.GetOrCreateValue(player);
        lock (state)
        {
            var start = ReferenceEquals(state.Last?.Session, session) ? state.Last : null;
            state.Move = new(++state.Generation, Environment.TickCount64, session, connection, kind,
                Game.SelectedEntity?.UniqueId ?? 0, player.Position, goal, start, state.Sequence, null, opcode);
            return state.Generation;
        }
    }

    internal static void CompleteMove(Player player, long generation, bool accepted)
    {
        if (!States.TryGetValue(player, out var state)) return;
        lock (state)
            if (state.Move?.Generation == generation)
                state.Move = state.Move with { MoveCallback = accepted };
    }

    public static MoveAttempt ReadMove(Player player, object session, object connection)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return null;
        lock (state)
            return state.Move is { } move && ReferenceEquals(move.Session, session)
                && ReferenceEquals(move.Connection, connection) ? move : null;
    }

    public static bool HasUnsettledScriptMove(Player player, object session, object connection)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return false;
        lock (state)
            return UnsettledScriptMove(state, session, connection) != null;
    }

    internal static bool CanDispatchAfterScriptCrossing(Player player, object session, object connection, long now)
    {
        if (!States.TryGetValue(player, out var state)) return true;
        lock (state)
        {
            var move = state.Move;
            if (!IsScriptCrossing(move, session, connection))
                return true;

            var accepted = state.Destination;
            var sample = state.Last;
            if (move.MoveCallback != true || !ConfirmsMove(move, accepted) || sample == null || sample.Tick < accepted.Tick
                || !WaypointProgress.RegionSettlementObserved(sample, accepted, accepted, move.Goal,
                    session, now, true, player.Movement.Moving, requireServerArrival: true))
                return false;

            // Dispatch must use the reconciled native origin. An idle interpolation
            // at the old goal cannot stand in for a newly reported correction.
            var origin = player.Position;
            return origin.Region.Id == sample.Position.Region.Id
                && origin.WorldId == sample.Position.WorldId && origin.LayerId == sample.Position.LayerId
                && origin.DistanceTo(sample.Position) <= .01
                && Math.Abs(origin.ZOffset - sample.Position.ZOffset) <= .1;
        }
    }

    internal static bool IsScriptCrossing(MoveAttempt move, object session, object connection)
        => move is { Opcode: 0x7021, Kind: "Script" or "TownConnector" }
            && ReferenceEquals(move.Session, session) && ReferenceEquals(move.Connection, connection)
            && move.EngineStart.Region.Id != move.Goal.Region.Id;

    private static MoveAttempt UnsettledScriptMove(State state, object session, object connection)
        => state.Move is { MoveCallback: false, Kind: "Script" or "TownConnector" } move
            && ReferenceEquals(move.Session, session) && ReferenceEquals(move.Connection, connection)
            && move.Generation != state.RetiredScriptMove ? move : null;

    internal static void ObserveLateScriptAcceptance(Player player, object session, object connection, long generation)
    {
        if (!States.TryGetValue(player, out var state)) return;
        lock (state)
            if (UnsettledScriptMove(state, session, connection) is { } move && move.Generation == generation
                && ConfirmsMove(move, state.Destination))
                state.RetiredScriptMove = generation;
    }

    public static bool TryReconcileUnsettledScriptMove(Player player, object session, object connection,
        long now, out Sample stopped)
    {
        stopped = null;
        if (player == null || !States.TryGetValue(player, out var state)) return false;
        lock (state)
        {
            var move = UnsettledScriptMove(state, session, connection);
            if (!CanReconcileScriptMove(move, state.Last, state.Destination, now, player.Movement.Moving))
                return false;
            state.RetiredScriptMove = move.Generation;
            stopped = state.Last;
            return true;
        }
    }

    public static bool CanReconcileScriptMove(MoveAttempt move, Sample stop, Sample destination, long now, bool moving)
        => move is { MoveCallback: false, Kind: "Script" or "TownConnector" }
            && stop != null && stop.Sequence > move.Baseline && stop.Tick >= move.Tick
            && CanRecover(stop, move.Session, now, true, !moving, destination)
            && (ConfirmsMove(move, destination) || MatchesDestination(move, stop.Position));

    public static bool ConfirmsMove(MoveAttempt move, Sample destination)
        => move?.Opcode == 0x7021 && destination?.Origin == "B021DestinationAccepted" && ReferenceEquals(destination.Session, move.Session)
        && destination.Sequence > move.Baseline && MatchesDestination(move, destination.Position);

    internal static bool MatchesDestination(MoveAttempt move, Position destination)
        => destination.Region.Id == move.Goal.Region.Id && destination.DistanceTo(move.Goal) <= .75;

    internal static bool ConfirmsCallback(MoveAttempt move, long generation, Movement movement, Sample destination)
        => move?.Generation == generation && movement.HasDestination
        && MatchesDestination(move, movement.Destination) && ConfirmsMove(move, destination);

    public static void Snapshot(Player player, object session, object connection, string reason, string decision, bool force = false)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return;
        lock (state)
        {
            var now = Environment.TickCount64;
            if (!force && (state.SnapshotCount >= 24 || state.LastSnapshot != 0 && now - state.LastSnapshot < 5000)) return;
            state.LastSnapshot = now;
            state.SnapshotCount++;
            var move = ReadMove(player, session, connection);
            var fix = ReferenceEquals(state.Last?.Session, session) ? state.Last : null;
            var accepted = move != null && ConfirmsMove(move, state.Destination);
            var start = move?.Start;
            double? displacement = start != null && fix != null && fix.Sequence > move.Baseline
                && move.Tick - start.Tick is >= 0 and <= 3000 && start.Position.Region.Id == fix.Position.Region.Id
                ? start.Position.DistanceTo(fix.Position) : null;
            static string Describe(Sample sample) => sample == null ? "none" : FormattableString.Invariant(
                $"{sample.Origin}#{sample.Sequence}:{sample.Position.Region.Id}/{sample.Position.X:0.0},{sample.Position.Y:0.0},{sample.Position.ZOffset:0.0}");
            Log.Notify(FormattableString.Invariant($"[Movement] reason={reason}; decision={decision}; session={RuntimeHelpers.GetHashCode(session)}; connection={RuntimeHelpers.GetHashCode(connection)}; actor={player.UniqueId}; generation={move?.Generation}; kind={move?.Kind}; targetId={move?.TargetId ?? Game.SelectedEntity?.UniqueId}; request={move?.Opcode:X4}; goal={move?.Goal}; callback={move?.MoveCallback}; matchedB021={accepted}; start={Describe(start)}; engineStart={move?.EngineStart}; lastServer={Describe(fix)}; sampleAgeMs={now - fix?.Tick}; displacementFromFreshFix={displacement:0.0}; moving={player.Movement.Moving}."));
        }
    }
    public static void Record(Player player, Position position, object session, string source = "ServerPosition")
    {
        if (player == null) return;
        var state = States.GetOrCreateValue(player);
        lock (state)
        {
            CheckTraversalBoundary(state, position, session, source == "CharacterSpawnSource");
            state.Last = new Sample(++state.Sequence, Environment.TickCount64, position, session) { Origin = source };
            if (source == "B023StopPosition" && state.Destination is { CommandSource: { } start } accepted
                && ReferenceEquals(accepted.Session, session) && start.Position.Region.Id == position.Region.Id
                && position.DistanceTo(start.Position) is >= 1.25 and <= 30
                && position.Region.Id == accepted.Position.Region.Id && position.DistanceTo(accepted.Position) <= .75)
            {
                RememberTraversed(state, start);
                RememberTraversed(state, state.Last);
            }
            Trace(state, player, position, session, source);
        }
    }

    private static void CheckTraversalBoundary(State state, Position position, object session, bool spawn)
    {
        if (!spawn && state.Last is { } last
            && ReferenceEquals(last.Session, session) && last.Position.Region.Id == position.Region.Id)
            return;

        state.Traversed.Clear();
        if (spawn)
        {
            state.Destination = null;
            return;
        }

        // Crossing into the region a live move is already heading for does not
        // invalidate the destination the server accepted for that move. Losing it
        // here forced every region transition into an unconfirmable move.
        if (state.Move is { } move && ReferenceEquals(move.Session, session)
            && move.Goal.Region.Id == position.Region.Id
            && state.Destination is { } destination && ReferenceEquals(destination.Session, session)
            && destination.Position.Region.Id == position.Region.Id)
            return;

        state.Destination = null;
    }

    internal static void ClearTraversal(Player player)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return;
        lock (state)
        {
            state.Traversed.Clear();
            state.Last = null;
            state.Destination = null;
        }
    }
    private static void RememberTraversed(State state, Sample sample)
    {
        if (state.Traversed.Count > 0 && state.Traversed[^1].Sequence >= sample.Sequence) return;
        if (state.Traversed.Count == 12) state.Traversed.RemoveAt(0);
        state.Traversed.Add(sample);
    }

    public static IReadOnlyList<Position> ReadTraversed(Player player, object session, ushort region, long now)
    {
        var positions = new List<Position>();
        if (player == null || !States.TryGetValue(player, out var state)) return positions;
        lock (state)
            for (int i = state.Traversed.Count - 1; i >= 0; i--)
            {
                var sample = state.Traversed[i];
                if (!ReferenceEquals(sample.Session, session) || sample.Position.Region.Id != region
                    || now - sample.Tick is < 0 or > 60000) break;
                positions.Add(sample.Position);
            }
        return positions;
    }
    public static Sample Read(Player player, object session)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return null;
        lock (state) return ReferenceEquals(state.Last?.Session, session) ? state.Last : null;
    }
    public static void RecordDestination(Player player, Position position, object session)
        => RecordDestination(player, position, session, null);

    internal static void RecordDestination(Player player, Position position, object session, Position? source)
    {
        if (player == null) return;
        var state = States.GetOrCreateValue(player);
        lock (state)
        {
            var tick = Environment.TickCount64;
            Sample commandSource = null;
            if (source is Position sourcePosition)
            {
                CheckTraversalBoundary(state, sourcePosition, session, false);
                commandSource = new Sample(++state.Sequence, tick, sourcePosition, session) { Origin = "B021Source" };
                state.Last = commandSource;
                Trace(state, player, sourcePosition, session, commandSource.Origin);
            }
            state.Destination = new Sample(++state.Sequence, tick, position, session)
                { Origin = "B021DestinationAccepted", CommandSource = commandSource };
            Trace(state, player, position, session, state.Destination.Origin);
        }
    }
    internal static void InvalidateStoppedMove(Player player)
    {
        if (!States.TryGetValue(player, out var state)) return;
        lock (state) { state.Last = null; state.Destination = null; }
    }
    // Opt-in, movement metadata only; bounded to one waypoint and 64 events.
    public static IDisposable BeginTrace(Player player, object session, Position target, bool enabled)
    {
        if (!enabled || player == null) return null;
        var state = States.GetOrCreateValue(player);
        lock (state) { state.Target = target; state.TraceSession = session; state.TraceUntil = Environment.TickCount64 + 120000; state.TraceCount = 0; Trace(state, player, player.Position, session, "EngineCommandStart_NotServerFix"); }
        return new TraceScope(state);
    }
    private sealed class TraceScope(State state) : IDisposable
    {
        public void Dispose() { lock (state) { state.Target = null; state.TraceSession = null; } }
    }
    private static void Trace(State state, Player player, Position value, object session, string source)
    {
        if (state.Target is not Position target || !ReferenceEquals(session, state.TraceSession)
            || Environment.TickCount64 > state.TraceUntil || state.TraceCount++ >= 64) return;
        var engine = player.Position;
        var confirmed = ReferenceEquals(state.Last?.Session, session) ? state.Last : null;
        string last = confirmed == null ? "none" : FormattableString.Invariant($"{confirmed.Sequence},{confirmed.Tick},{confirmed.Position.Region.Id},{confirmed.Position.X},{confirmed.Position.Y},{confirmed.Position.ZOffset}");
        Log.Notify(FormattableString.Invariant($"[MoveTrace] tick={Environment.TickCount64}; session={RuntimeHelpers.GetHashCode(session)}; seq={state.Sequence}; source={source}; region={value.Region.Id}; position=({value.X},{value.Y},{value.ZOffset}); target=({target.Region.Id},{target.X},{target.Y},{target.ZOffset}); distance={value.DistanceTo(target)}; lastConfirmed=({last}); engineBefore=({engine.Region.Id},{engine.X},{engine.Y},{engine.ZOffset}); moving={player.Movement.Moving}; mounted={player.HasActiveVehicle}"));
    }
    public static Sample ReadDestination(Player player, object session)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return null;
        lock (state) return ReferenceEquals(state.Destination?.Session, session) ? state.Destination : null;
    }
}

// One bounded waypoint observation; it cannot send, retry, teleport or mutate movement state.
public sealed class WaypointProgress
{
    // Native dead reckoning advances validated walk sequences; explicit strict evidence remains opt-in.
    public static bool UseNativeProgress(bool validatedRoute, bool experimental, bool strictEvidence)
        => !strictEvidence && (validatedRoute || experimental);
    public static string ClassifyFailure(string failure, WaypointPositions.Sample sample, long baseline, long now)
    {
        if (failure != "StuckOrMissingServerProgress" && failure != "StuckOrMissingEngineProgress" && failure != "WaypointTimeout") return failure;
        return sample == null || sample.Sequence <= baseline || sample.Tick > now || now - sample.Tick > 3000
            ? "PositionEvidenceUnavailable" : "NoObservedServerProgress";
    }
    private readonly Position _start, _target;
    private readonly long _baseline, _deadline;
    private long _lastSequence, _lastProgress;
    private double _bestDistance;
    private bool _verificationIssued;
    private bool _estimatedProgressObserved;

    // Experimental native dead reckoning, not independent observation of physical movement.
    // A caller must bound the entire trial; this method never authorizes replanning.
    public string ObserveCompatibility(long now, Position estimate, WaypointPositions.Sample source,
        WaypointPositions.Sample destination, object session, bool moving, bool current, bool redirected, bool accepted)
    {
        if (!current) return "Interrupted";
        if (!accepted) return "MoveNotAcknowledged";
        if (redirected) return "MovementRedirected";
        if (estimate.Region.Id != _start.Region.Id && estimate.Region.Id != _target.Region.Id) return "UnexpectedPosition";
        // Check both the observed last position and the destination's command source (B021Source)
        // for arrival. After a region transition the observed sample may be stale (spawn position)
        // while the B021Source carries the fresh server-confirmed movement origin.
        // The B021Source is checked even when its sequence equals _lastSequence, because
        // WaypointPositions.Read returns state.Last which IS the B021Source after RecordDestination.
        WaypointPositions.Sample[] candidates = { source, destination?.CommandSource };
        foreach (var candidate in candidates)
        {
            if (candidate == null || candidate.Sequence < _baseline) continue;
            bool isB021Source = candidate.Origin == "B021Source";
            if (!isB021Source && candidate.Sequence <= _lastSequence) continue;
            if (!ReferenceEquals(candidate.Session, session) || candidate.Tick > now || now - candidate.Tick > 3000) continue;
            var p = candidate.Position;
            if ((p.Region.Id != _start.Region.Id && p.Region.Id != _target.Region.Id) || !float.IsFinite(p.X) || !float.IsFinite(p.Y)
                || !float.IsFinite(p.ZOffset)) continue;
            // Correction must lie within the current short segment's corridor.
            double dx = _target.X - _start.X, dy = _target.Y - _start.Y;
            double length2 = dx * dx + dy * dy;
            double t = length2 == 0 ? 0 : Math.Clamp(((p.X - _start.X) * dx + (p.Y - _start.Y) * dy) / length2, 0, 1);
            double ex = p.X - (_start.X + t * dx), ey = p.Y - (_start.Y + t * dy);
            if (ex * ex + ey * ey > 9) continue;
            if (!isB021Source) _lastSequence = candidate.Sequence;
            // On a region-changing leg, a coincident coordinate in the origin region is not
            // arrival: the crossing must be corroborated by a sample in the target region.
            if (!moving && p.DistanceTo(_target) <= 3
                && (_start.Region.Id == _target.Region.Id || p.Region.Id == _target.Region.Id)) return "Arrived";
        }
        if (moving && estimate.DistanceTo(_start) > .25 && estimate.DistanceTo(_target) > .25)
            _estimatedProgressObserved = true;
        var state = ObserveEngine(now, estimate, moving, current, redirected, accepted);
        return state == "ArrivedByEngine"
            ? (_estimatedProgressObserved ? "EstimatedStepComplete" : "EstimatedProgressUnobserved") : state;
    }
    // Engine completion is only a trigger for one native position-verification move,
    // never arrival evidence. A failed/unknown verification cannot be repeated.
    public bool TryBeginVerification(bool engineCandidate, bool current, bool accepted)
    {
        if (!engineCandidate || !current || !accepted || _verificationIssued) return false;
        _verificationIssued = true;
        return true;
    }
    public static string CheckVerification(WaypointPositions.Sample source, long baseline, long now, Position target)
    {
        if (source == null || source.Sequence <= baseline || source.Tick > now || now - source.Tick > 3000)
            return "ArrivalUnobserved";
        if (!double.IsFinite(source.Position.DistanceTo(target)) || !float.IsFinite(source.Position.ZOffset))
            return "InvalidPosition";
        return source.Position.Region.Id == target.Region.Id && source.Position.DistanceTo(target) <= 3
            ? "ArrivalObserved" : "ServerPositionCorrection";
    }

    // A region-changing leg is never complete on engine dead reckoning or B021 acceptance alone.
    // Live maintenance-8 incident: step 24 reported EstimatedStepComplete into a new region while
    // the last server fix was still the B021Source at the origin region; step 25 was then sent
    // from the engine estimate and timed out against another actor's B021. Only a fresh
    // packet-derived stop/correction in the target region proves the crossing actually settled.
    public static bool RegionSettlementObserved(
        WaypointPositions.Sample observed,
        WaypointPositions.Sample accepted,
        WaypointPositions.Sample destination,
        Position target,
        object session,
        long now,
        bool current,
        bool moving,
        bool requireServerArrival)
    {
        if (observed != null
            && WaypointPositions.IsStoppedAfterMove(observed, accepted, destination, session,
                now, current, moving)
            && observed.Position.Region.Id == target.Region.Id
            && observed.Position.DistanceTo(target) <= 3)
            return true;
        return requireServerArrival
            && WaypointPositions.IsScriptArrivalCorrection(observed, accepted, target,
                session, now, !moving);
    }

    public WaypointProgress(Position start, Position target, long baseline, long now, long timeout = 60000)
    {
        _start = start; _target = target; _baseline = baseline; _lastSequence = baseline;
        _lastProgress = now; _deadline = now + Math.Clamp(timeout, 1000, 120000);
        _bestDistance = start.DistanceTo(target);
    }
    public string Observe(long now, WaypointPositions.Sample sample, bool moving, bool current, bool redirected)
    {
        if (!current) return "Interrupted";
        if (redirected) return "MovementRedirected";
        if (sample != null && sample.Sequence > _baseline && sample.Sequence >= _lastSequence
            && sample.Tick <= now && now - sample.Tick <= 3000)
        {
            var distance = sample.Position.DistanceTo(_target);
            if (!double.IsFinite(distance) || !float.IsFinite(sample.Position.ZOffset)) return "InvalidPosition";
            if (sample.Position.Region.IsDungeon != _start.Region.IsDungeon || sample.Position.DistanceTo(_start) > 155)
                return "UnexpectedPosition";
            if (sample.Sequence > _lastSequence)
            {
                if (distance < _bestDistance - .25) { _bestDistance = distance; _lastProgress = now; }
                _lastSequence = sample.Sequence;
            }
            if (sample.Position.Region.Id == _target.Region.Id && distance <= 3 && !moving && now - sample.Tick <= 3000) return "Arrived";
        }
        if (now >= _deadline) return "WaypointTimeout";
        if (now - _lastProgress >= 15000) return "StuckOrMissingServerProgress";
        return "Waiting";
    }

    // Native FunSro position/movement state after a matching server movement acceptance.
    // This deliberately does not label interpolated engine state as a server source-position sample.
    public string ObserveEngine(long now, Position position, bool moving, bool current, bool redirected, bool accepted)
    {
        if (!current) return "Interrupted";
        if (!accepted) return "MoveNotAcknowledged";
        if (redirected) return "MovementRedirected";
        var distance = position.DistanceTo(_target);
        if (!double.IsFinite(distance) || !float.IsFinite(position.ZOffset)) return "InvalidPosition";
        if (position.Region.IsDungeon != _start.Region.IsDungeon || position.DistanceTo(_start) > 155) return "UnexpectedPosition";
        if (distance < _bestDistance - .25) { _bestDistance = distance; _lastProgress = now; }
        if (position.Region.Id == _target.Region.Id && distance <= 3 && !moving) return "ArrivedByEngine";
        if (now >= _deadline) return "WaypointTimeout";
        if (now - _lastProgress >= 15000) return "StuckOrMissingEngineProgress";
        return "Waiting";
    }
}
