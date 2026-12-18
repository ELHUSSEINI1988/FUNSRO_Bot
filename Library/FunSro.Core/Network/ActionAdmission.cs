using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FunSro.Core.Components;
using FunSro.Core.Objects;

namespace FunSro.Core.Network;

/// <summary>
///     Tracks the single action (skill or basic attack) that may be outstanding on a server
///     connection, and the native evidence that releases it.
/// </summary>
/// <remarks>
///     Extracted from <see cref="PacketManager" /> so the admission rules live next to their state
///     instead of the packet dispatcher. Every entry point locks the gate object supplied by the
///     owner, which is the same object that guards the packet callback list; admission, callbacks
///     and sending are therefore observed as one transaction.
/// </remarks>
internal sealed class ActionAdmission
{
    private sealed class State
    {
        public bool Pending;
        public bool Tracked;
        public object Player, Run;
        public uint Skill, Target;
        public long LastProgress, Duration;
        public bool RecoveryAttempted;
        public object CancellationPlayer;
        public long CancellationStarted;
        public bool CancellationWaitLogged;
        public int Recoveries;
        public WaypointPositions.Sample Approach;
        public Position? ApproachTarget;
        public readonly Dictionary<uint, long> RetryAfter = new();
    }

    private static readonly ConditionalWeakTable<object, State> States = new();
    private readonly object _gate;

    internal ActionAdmission(object gate)
    {
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
    }

    internal bool HasPending(object owner)
    {
        lock (_gate)
            return owner != null && States.TryGetValue(owner, out var state)
                && (state.Pending || state.CancellationPlayer != null);
    }

    internal bool TryBeginCancellation(object owner, Player player, long now, bool unresolvedPetAction = false)
    {
        lock (_gate)
        {
            var state = States.GetOrCreateValue(owner);
            if (state.CancellationPlayer != null || (!state.Pending && !player.InAction && !unresolvedPetAction)) return false;
            state.CancellationPlayer = player;
            state.CancellationStarted = now;
            state.CancellationWaitLogged = false;
            return true;
        }
    }

    internal bool AwaitingCancellation(object owner, Player player, long now, out bool overdue)
    {
        lock (_gate)
        {
            overdue = false;
            if (owner == null || player == null || !States.TryGetValue(owner, out var state)
                || !ReferenceEquals(state.CancellationPlayer, player)) return false;
            overdue = !state.CancellationWaitLogged && now - state.CancellationStarted >= 5000;
            state.CancellationWaitLogged |= overdue;
            return true;
        }
    }

    internal bool ObserveCancellationExit(object owner, Player player)
    {
        lock (_gate)
        {
            if (owner == null || player == null || !States.TryGetValue(owner, out var state)
                || !ReferenceEquals(state.CancellationPlayer, player)) return false;
            state.CancellationPlayer = null;
            state.Pending = false;
            state.Tracked = false;
            return true;
        }
    }

    internal void EndSession(object owner)
    {
        lock (_gate)
            if (owner != null) States.Remove(owner);
    }

    internal void MarkRequested(object owner)
    {
        lock (_gate)
            if (owner != null)
                States.GetOrCreateValue(owner).Pending = true;
    }

    internal bool IsSkillDeferred(uint skill)
    {
        lock (_gate)
        {
            var owner = Kernel.Proxy?.Server;
            return owner != null && States.TryGetValue(owner, out var state)
                && ReferenceEquals(state.Player, Game.Player) && ReferenceEquals(state.Run, Kernel.Bot?.TokenSource)
                && state.RetryAfter.TryGetValue(skill, out var tick) && Environment.TickCount64 < tick;
        }
    }

    // Only native action responses release this admission reservation; never a timer.
    internal void ObserveActionResponse(object owner, bool ended = false)
    {
        lock (_gate)
        {
            if (owner == null || !States.TryGetValue(owner, out var state))
                return;
            state.Pending = false;
            if (ended)
                state.Tracked = false;
        }
    }

    internal void ObserveRecurringAction(object owner)
    {
        lock (_gate)
        {
            // B074 reports action state, without a skill or target identity.
            if (owner != null && States.TryGetValue(owner, out var state) && !state.Tracked)
                state.Pending = false;
        }
    }

    internal void ObserveSkillAcceptance(object owner, uint skill, uint target)
    {
        lock (_gate)
        {
            if (owner == null || !States.TryGetValue(owner, out var state))
                return;
            if (!state.Tracked)
            {
                state.Pending = false;
                return;
            }

            var player = Game.Player;
            if (player == null || !ReferenceEquals(state.Player, player)
                || !ReferenceEquals(state.Run, Kernel.Bot?.TokenSource)
                || (state.Skill != 0 && state.Skill != skill)
                || (state.Target != target && !(target == 0 && state.Target == player.UniqueId)))
                return;

            state.Pending = false;
            state.LastProgress = Environment.TickCount64;
        }
    }

    internal void ObserveSkillProgress(object owner, uint skill, uint target, bool completed)
    {
        lock (_gate)
        {
            if (owner == null || !States.TryGetValue(owner, out var state)
                || !ReferenceEquals(state.Player, Game.Player) || !ReferenceEquals(state.Run, Kernel.Bot?.TokenSource)
                || !state.Tracked || (state.Skill != 0 && state.Skill != skill)
                || (state.Target != 0 && state.Target != target))
                return;

            state.LastProgress = Environment.TickCount64;
            if (completed)
                state.Recoveries = 0;
        }
    }

    internal uint ObserveSkillRejection(object owner, bool ended)
    {
        lock (_gate)
        {
            uint target = 0;
            if (owner != null && States.TryGetValue(owner, out var state) && state.Pending && state.Tracked
                && ReferenceEquals(state.Player, Game.Player) && ReferenceEquals(state.Run, Kernel.Bot?.TokenSource))
            {
                state.RetryAfter[state.Skill] = Environment.TickCount64 + 3000;
                target = state.Target;
            }

            ObserveActionResponse(owner, ended);
            return target;
        }
    }

    internal static bool IsStalledTrainingAction(long elapsed, long expectedDuration, int grace, bool pendingOrActive,
        bool moving, bool recoveryAttempted)
        => pendingOrActive && !moving && !recoveryAttempted && elapsed >= expectedDuration + grace;

    internal bool TryBeginRecovery(int grace, out uint skill, out uint target, out bool exhausted)
    {
        lock (_gate)
        {
            skill = target = 0;
            exhausted = false;

            var player = Game.Player;
            var run = Kernel.Bot?.TokenSource;
            var proxy = Kernel.Proxy;
            var server = proxy?.Server;
            if (player == null || run == null || run.IsCancellationRequested || !Game.Ready
                || Kernel.Bot.Running != true || server?.IsConnected != true
                || !States.TryGetValue(server, out var state)
                || !state.Tracked || state.CancellationPlayer != null
                || !ReferenceEquals(state.Player, player) || !ReferenceEquals(state.Run, run))
                return false;

            var now = Environment.TickCount64;
            var sample = WaypointPositions.Read(player, proxy);
            if (state.ApproachTarget is { } goal && HasConfirmedApproach(state.Approach, sample, goal, now))
            {
                state.Approach = sample;
                state.LastProgress = now;
            }

            if (!IsStalledTrainingAction(now - state.LastProgress, state.Duration, grace,
                state.Pending || player.InAction, player.Movement.Moving, state.RecoveryAttempted))
                return false;

            state.RecoveryAttempted = true;
            skill = state.Skill;
            target = state.Target;
            exhausted = ++state.Recoveries > 2;
            state.RetryAfter[skill] = Environment.TickCount64 + grace;
            return true;
        }
    }

    internal static bool HasConfirmedApproach(WaypointPositions.Sample before, WaypointPositions.Sample after,
        Position target, long now)
        => before != null && after != null && after.Sequence > before.Sequence
        && ReferenceEquals(before.Session, after.Session) && now - after.Tick is >= 0 and <= 3000
        && after.Tick - before.Tick is > 0 and <= 15000
        && before.Position.Region.Id == after.Position.Region.Id && after.Position.Region.Id == target.Region.Id
        && before.Position.DistanceTo(after.Position) >= 1
        && before.Position.DistanceTo(target) - after.Position.DistanceTo(target) >= 1;

    /// <summary>
    ///     Records a new action if the skill is not backing off. Returns <see langword="false" />
    ///     when the caller must not send.
    /// </summary>
    internal bool TryRecord(object server, Player player, object run, uint skill, uint target, long duration,
        WaypointPositions.Sample approach, Position? approachTarget)
    {
        lock (_gate)
        {
            var state = States.GetOrCreateValue(server);
            if (!ReferenceEquals(state.Player, player) || !ReferenceEquals(state.Run, run))
            {
                state.Recoveries = 0;
                state.RetryAfter.Clear();
            }

            if (state.RetryAfter.TryGetValue(skill, out var retryAfter) && Environment.TickCount64 < retryAfter)
                return false;

            state.RetryAfter.Remove(skill);
            state.Player = player;
            state.Run = run;
            state.Skill = skill;
            state.Target = target;
            state.Approach = approach;
            state.ApproachTarget = approachTarget;
            state.Duration = duration;
            state.LastProgress = Environment.TickCount64;
            state.RecoveryAttempted = false;
            state.Tracked = true;
            state.Pending = true;
            return true;
        }
    }
}
