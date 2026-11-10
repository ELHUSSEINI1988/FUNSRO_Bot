using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TNBot.Core.Components;
using TNBot.Core.Objects.Spawn;

namespace TNBot.Core.Network;

public class PacketManager
{
    private sealed class PendingActionState
    {
        public bool Pending;
        public bool Tracked;
        public object Player, Run;
        public uint Skill, Target;
        public long LastProgress, Duration;
        public bool RecoveryAttempted;
        public int Recoveries;
        public WaypointPositions.Sample Approach;
        public TNBot.Core.Objects.Position? ApproachTarget;
        public readonly Dictionary<uint, long> RetryAfter = new();
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, PendingActionState> PendingActions = new();
    public static bool HasPendingAction(object owner)
    { lock (_lock) return owner != null && PendingActions.TryGetValue(owner, out var state) && state.Pending; }
    internal static void MarkActionRequested(object owner)
    { lock (_lock) { if (owner != null) PendingActions.GetOrCreateValue(owner).Pending = true; } }

    public static bool IsSkillDeferred(uint skill)
    {
        lock (_lock)
        {
            var owner = Kernel.Proxy?.Server;
            return owner != null && PendingActions.TryGetValue(owner, out var state)
                && ReferenceEquals(state.Player, Game.Player) && ReferenceEquals(state.Run, Kernel.Bot?.TokenSource)
                && state.RetryAfter.TryGetValue(skill, out var tick) && System.Environment.TickCount64 < tick;
        }
    }
    // Only native action responses release this admission reservation; never a timer.
    public static void ObserveActionResponse(object owner, bool ended = false)
    {
        lock (_lock)
        {
            if (owner == null || !PendingActions.TryGetValue(owner, out var state)) return;
            state.Pending = false;
            if (ended) state.Tracked = false;
        }
    }

    internal static void ObserveRecurringAction(object owner)
    {
        lock (_lock)
        {
            // B074 reports action state, without a skill or target identity.
            if (owner != null && PendingActions.TryGetValue(owner, out var state) && !state.Tracked)
                state.Pending = false;
        }
    }

    internal static void ObserveSkillAcceptance(object owner, uint skill, uint target)
    {
        lock (_lock)
        {
            if (owner == null || !PendingActions.TryGetValue(owner, out var state)) return;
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
            state.LastProgress = System.Environment.TickCount64;
        }
    }
    public static void ObserveSkillProgress(object owner, uint skill, uint target, bool completed)
    {
        lock (_lock)
        {
            if (owner == null || !PendingActions.TryGetValue(owner, out var state)
                || !ReferenceEquals(state.Player, Game.Player) || !ReferenceEquals(state.Run, Kernel.Bot?.TokenSource)
                || !state.Tracked || (state.Skill != 0 && state.Skill != skill)
                || (state.Target != 0 && state.Target != target)) return;
            state.LastProgress = System.Environment.TickCount64;
            if (completed) state.Recoveries = 0;
        }
    }

    internal static uint ObserveSkillRejection(object owner, bool ended)
    {
        lock (_lock)
        {
            uint target = 0;
            if (owner != null && PendingActions.TryGetValue(owner, out var state) && state.Pending && state.Tracked
                && ReferenceEquals(state.Player, Game.Player) && ReferenceEquals(state.Run, Kernel.Bot?.TokenSource))
            {
                state.RetryAfter[state.Skill] = System.Environment.TickCount64 + 3000;
                target = state.Target;
            }
            ObserveActionResponse(owner, ended);
            return target;
        }
    }

    internal static bool IsStalledTrainingAction(long elapsed, long expectedDuration, int grace, bool pendingOrActive,
        bool moving, bool recoveryAttempted)
        => pendingOrActive && !moving && !recoveryAttempted && elapsed >= expectedDuration + grace;

    public static bool TryBeginTrainingActionRecovery(int grace, out uint skill, out uint target, out bool exhausted)
    {
        lock (_lock)
        {
            skill = target = 0;
            exhausted = false;
            var player = Game.Player;
            var run = Kernel.Bot?.TokenSource;
            var proxy = Kernel.Proxy;
            var server = proxy?.Server;
            if (player == null || run == null || run.IsCancellationRequested || !Game.Ready
                || Kernel.Bot.Running != true || server?.IsConnected != true
                || !PendingActions.TryGetValue(server, out var state)
                || !state.Tracked
                || !ReferenceEquals(state.Player, player) || !ReferenceEquals(state.Run, run)) return false;
            var now = Environment.TickCount64;
            var sample = WaypointPositions.Read(player, proxy);
            if (state.ApproachTarget is { } goal && HasConfirmedApproach(state.Approach, sample, goal, now))
            {
                state.Approach = sample;
                state.LastProgress = now;
            }
            if (!IsStalledTrainingAction(now - state.LastProgress, state.Duration, grace,
                state.Pending || player.InAction, player.Movement.Moving, state.RecoveryAttempted)) return false;
            state.RecoveryAttempted = true;
            skill = state.Skill;
            target = state.Target;
            exhausted = ++state.Recoveries > 2;
            state.RetryAfter[skill] = System.Environment.TickCount64 + grace;
            return true;
        }
    }

    internal static bool HasConfirmedApproach(WaypointPositions.Sample before, WaypointPositions.Sample after,
        TNBot.Core.Objects.Position target, long now)
        => before != null && after != null && after.Sequence > before.Sequence
        && ReferenceEquals(before.Session, after.Session) && now - after.Tick is >= 0 and <= 3000
        && after.Tick - before.Tick is > 0 and <= 15000
        && before.Position.Region.Id == after.Position.Region.Id && after.Position.Region.Id == target.Region.Id
        && before.Position.DistanceTo(after.Position) >= 1
        && before.Position.DistanceTo(target) - after.Position.DistanceTo(target) >= 1;

    public static bool TrySendSkillAction(Packet packet, uint skill, uint target, long duration, params AwaitCallback[] callbacks)
    {
        var approachTarget = SpawnManager.GetEntity<SpawnedMonster>(target)?.Position;
        lock (_lock)
        {
            var owner = Kernel.Proxy; var server = owner?.Server;
            var training = Kernel.Bot;
            if (Kernel.OfflineMode || !Game.Ready || server?.IsConnected != true || Game.Player == null
                || HasPendingAction(server)) return false;
            var player = Game.Player;
            var trainingArea = training?.Botbase?.Area;
            var allowStaleFellowPotion = training?.Running == true
                && training.TokenSource?.IsCancellationRequested == false
                && training.Botbase?.Name == "TNBot.Training"
                && !TNBot.Core.Components.ScriptManager.Running && player.Teleportation == null
                && !player.Movement.Moving && trainingArea is { } area
                && area.Position.Region.Id == player.Position.Region.Id
                && !TNBot.Core.Client.RegionInfoManager.IsTownRegion(player.Position.Region)
                && area.Position.DistanceTo(player.Position) <= area.Radius;
            if (TNBot.Core.Components.ItemUseEvidence.BlocksTrainingSkill(server, allowStaleFellowPotion)) return false;
            if (!packet.Locked) packet.Lock();
            var bytes = packet.GetBytes();
            if (packet.Opcode != 0x7074 || bytes.Length < 2 || bytes[0] != 1 || bytes[1] != (skill == 0 ? 1 : 4))
                throw new System.ArgumentException("Execute-skill or basic attack packet required", nameof(packet));
            var state = PendingActions.GetOrCreateValue(server);
            var run = Kernel.Bot?.TokenSource;
            if (!ReferenceEquals(state.Player, Game.Player) || !ReferenceEquals(state.Run, run))
            {
                state.Recoveries = 0;
                state.RetryAfter.Clear();
            }
            if (state.RetryAfter.TryGetValue(skill, out var retryAfter) && System.Environment.TickCount64 < retryAfter)
                return false;
            state.RetryAfter.Remove(skill);
            _callbacks.AddRange(callbacks);
            state.Player = Game.Player;
            state.Run = run;
            state.Skill = skill;
            state.Tracked = true;
            state.Target = target;
            state.Approach = WaypointPositions.Read(player, owner);
            state.ApproachTarget = approachTarget;
            state.Duration = duration;
            state.LastProgress = System.Environment.TickCount64;
            state.RecoveryAttempted = false;
            MarkActionRequested(server);
            server.Send(packet);
            return true;
        }
    }

    internal static bool TrySendTrainingCancellation(Packet packet, AwaitCallback callback,
        Server server, TNBot.Core.Objects.Player player, System.Threading.CancellationToken cancellation)
    {
        lock (_lock)
        {
            if (Kernel.OfflineMode || !Game.Ready || cancellation.IsCancellationRequested
                || Kernel.Bot?.Running != true || !ReferenceEquals(Game.Player, player)
                || !ReferenceEquals(Kernel.Proxy?.Server, server) || server?.IsConnected != true
                || (!player.InAction && !HasPendingAction(server))) return false;
            if (!packet.Locked) packet.Lock();
            _callbacks.Add(callback);
            server.Send(packet);
            return true;
        }
    }
    public static bool SendObservedItemUse(Packet packet, Proxy owner, Server connection, AwaitCallback callback,
        TNBot.Core.Objects.Player player, System.Threading.CancellationToken cancellation = default)
        => SendObservedItemUse(packet, owner, connection, callback, player, cancellation, null);

    public static bool SendObservedItemUse(Packet packet, Proxy owner, Server connection, AwaitCallback callback,
        TNBot.Core.Objects.Player player, System.Threading.CancellationToken cancellation, System.Func<bool> reserve)
    {
        if (packet.Opcode != 0x704C) throw new System.ArgumentException("Item-use packet required", nameof(packet));
        lock (_lock)
        {
            if (Kernel.OfflineMode || cancellation.IsCancellationRequested || !Game.Ready || player == null
                || !ReferenceEquals(Game.Player, player) || owner == null || connection == null || !ReferenceEquals(Kernel.Proxy, owner)
                || !ReferenceEquals(owner.Server, connection) || !connection.IsConnected) return false;
            // Admission and reservation share the same gate as ordinary bot item uses.
            if (TNBot.Core.Components.ItemUseEvidence.HasPending(connection)) return false;
            if (reserve != null && !reserve()) return false;
            if (!packet.Locked) packet.Lock();
            _callbacks.Add(callback);
            TNBot.Core.Components.ItemUseEvidence.Request(connection, packet);
            connection.Send(packet);
            return true;
        }
    }
    // Login continuations must never redirect a delayed request into a replacement connection.
    public static bool SendIfCurrent(Packet packet, Proxy owner, Server connection)
    {
        if (Kernel.OfflineMode || owner == null || connection == null || !ReferenceEquals(Kernel.Proxy, owner)
            || !ReferenceEquals(owner.Server, connection) || !connection.IsConnected) return false;
        connection.Send(packet); // Same native protocol/security queue as SendPacket.
        return true;
    }
    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private static readonly object _lock = new();

    /// <summary>
    ///     Gets the handlers.
    /// </summary>
    /// <value>
    ///     The handlers.
    /// </value>
    internal static List<IPacketHandler> Handlers;

    /// <summary>
    ///     Gets the hooks.
    /// </summary>
    internal static List<IPacketHook> Hooks;

    /// <summary>
    ///     The callbacks
    /// </summary>
    private static readonly List<AwaitCallback> _callbacks = new();

    /// <summary>
    ///     Registers the handler.
    /// </summary>
    /// <param name="handler">The handler.</param>
    public static void RegisterHandler(IPacketHandler handler)
    {
        if (Handlers == null)
            Handlers = new List<IPacketHandler>();

        Handlers.Add(handler);
    }

    /// <summary>
    ///     Removes the handler.
    /// </summary>
    /// <param name="handler">The handler.</param>
    public static void RemoveHandler(IPacketHandler handler)
    {
        Handlers?.Remove(handler);
    }

    /// <summary>
    ///     Registers the hook.
    /// </summary>
    /// <param name="hook">The hook.</param>
    public static void RegisterHook(IPacketHook hook)
    {
        if (Hooks == null)
            Hooks = new List<IPacketHook>();

        Hooks.Add(hook);
    }

    /// <summary>
    ///     Removes the hook.
    /// </summary>
    /// <param name="hook">The hook.</param>
    public static void RemoveHook(IPacketHook hook)
    {
        Hooks?.Remove(hook);
    }

    /// <summary>
    ///     Calls the specified packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <param name="destination">The destination.</param>
    internal static void CallHandler(Packet packet, PacketDestination destination)
    {
        if (Handlers == null)
            return;

        foreach (
            var handler in Handlers.Where(handler =>
                handler != null && handler.Opcode == packet.Opcode && handler.Destination == destination
            )
        )
        {
            handler.Invoke(packet);
            packet.SeekRead(0, SeekOrigin.Begin);
        }
    }

    /// <summary>
    ///     Calls the registered hooks and returns a replaced packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <param name="destination">The destination.</param>
    /// <returns></returns>
    internal static Packet CallHook(Packet packet, PacketDestination destination)
    {
        var hooks = Hooks?.Where(hook =>
            packet != null && hook.Opcode == packet.Opcode && hook.Destination == destination
        );
        foreach (var hook in hooks)
            packet = hook.ReplacePacket(packet);

        return packet;
    }

    /// <summary>
    ///     Calls the callback.
    /// </summary>
    /// <param name="packet">The packet.</param>
    internal static void CallCallback(Packet packet)
    {
        lock (_lock)
        {
            var tempCallbacks = _callbacks.Where(c => c.ResponseOpcode == packet.Opcode);

            foreach (var callback in tempCallbacks)
            {
                packet.SeekRead(0, SeekOrigin.Begin);
                callback.Invoke(packet);
            }

            _callbacks.RemoveAll(c => c.IsClosed);
        }
    }

    /// <summary>
    ///     Sends the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <param name="destination">The destination.</param>
    public static void SendPacket(Packet packet, PacketDestination destination)
    {
        if (Kernel.OfflineMode)
            return;
        if (Kernel.Proxy == null)
            return;

        if (!packet.Locked)
            packet.Lock();

        try
        {
            switch (destination)
            {
                case PacketDestination.Client:
                    if (!Game.Clientless)
                        Kernel.Proxy.Client?.Send(packet);
                    break;

                case PacketDestination.Server:
                    var owner = Kernel.Proxy;
                    if (owner?.Server != null)
                    {
                        if (packet.Opcode == 0x704C)
                        {
                            lock (_lock)
                            {
                                TNBot.Core.Components.ItemUseEvidence.Request(owner.Server, packet);
                                owner.Server.Send(packet);
                            }
                        }
                        else owner.Server.Send(packet);
                    }
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }

    /// <summary>
    ///     Sends the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <param name="destination">The destination.</param>
    /// <param name="callback">The callback.</param>
    public static void SendPacket(Packet packet, PacketDestination destination, params AwaitCallback[] callbacks)
    {
        if (Kernel.OfflineMode)
            return;
        if (Kernel.Proxy == null)
            return;

        lock (_lock)
        {
            _callbacks.AddRange(callbacks);
        }

        SendPacket(packet, destination);
    }

    /// <summary>
    ///     Gets the handlers by the specified opcode. If none specified, all handlers will be returned.
    /// </summary>
    /// <param name="opcode">The opcode.</param>
    /// <returns></returns>
    public static List<IPacketHandler> GetHandlers(ushort? opcode = null)
    {
        if (opcode == null)
            return Handlers;

        return Handlers.Where(h => h.Opcode == opcode).ToList();
    }

    /// <summary>
    ///     Gets the hooks by the specified opcode. If none specified, all hooks will be returned.
    /// </summary>
    /// <param name="opcode">The opcode.</param>
    /// <returns></returns>
    public static List<IPacketHook> GetHooks(ushort? opcode = null)
    {
        return opcode == null ? Hooks : Hooks.Where(h => h.Opcode == opcode).ToList();
    }
}
