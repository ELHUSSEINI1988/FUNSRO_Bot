using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FunSro.Core.Components;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Network;

public class PacketManager
{
    /// <summary>
    ///     Guards the callback list and the action-admission state. Both must change as one
    ///     transaction so a response cannot be observed between admission and callback
    ///     registration.
    /// </summary>
    private static readonly object _lock = new();

    private static readonly ActionAdmission Admission = new(_lock);

    // The admission API stays on PacketManager because plugins, botbases and the phase8 probes
    // call it here. The state and rules live in ActionAdmission.
    public static bool HasPendingAction(object owner) => Admission.HasPending(owner);

    internal static void MarkActionRequested(object owner) => Admission.MarkRequested(owner);

    public static bool IsSkillDeferred(uint skill) => Admission.IsSkillDeferred(skill);

    // Only native action responses release this admission reservation; never a timer.
    public static void ObserveActionResponse(object owner, bool ended = false) => Admission.ObserveActionResponse(owner, ended);

    internal static void ObserveRecurringAction(object owner) => Admission.ObserveRecurringAction(owner);

    internal static void ObserveSkillAcceptance(object owner, uint skill, uint target) =>
        Admission.ObserveSkillAcceptance(owner, skill, target);

    public static void ObserveSkillProgress(object owner, uint skill, uint target, bool completed) =>
        Admission.ObserveSkillProgress(owner, skill, target, completed);

    internal static uint ObserveSkillRejection(object owner, bool ended) => Admission.ObserveSkillRejection(owner, ended);

    internal static bool IsStalledTrainingAction(long elapsed, long expectedDuration, int grace, bool pendingOrActive,
        bool moving, bool recoveryAttempted)
        => ActionAdmission.IsStalledTrainingAction(elapsed, expectedDuration, grace, pendingOrActive, moving, recoveryAttempted);

    public static bool TryBeginTrainingActionRecovery(int grace, out uint skill, out uint target, out bool exhausted) =>
        Admission.TryBeginRecovery(grace, out skill, out target, out exhausted);

    internal static bool HasConfirmedApproach(WaypointPositions.Sample before, WaypointPositions.Sample after,
        FunSro.Core.Objects.Position target, long now)
        => ActionAdmission.HasConfirmedApproach(before, after, target, now);

    public static bool TrySendSkillAction(Packet packet, uint skill, uint target, long duration, params AwaitCallback[] callbacks)
    {
        var approachTarget = SpawnManager.GetEntity<SpawnedMonster>(target)?.Position;
        lock (_lock)
        {
            var owner = Kernel.Proxy; var server = owner?.Server;
            var training = Kernel.Bot;
            if (Kernel.OfflineMode || !Game.Ready || server?.IsConnected != true || Game.Player == null
                || HasPendingAction(server) || HasOpenTrainingMovement(server)) return false;
            var player = Game.Player;
            var trainingArea = training?.Botbase?.Area;
            var allowStaleFellowPotion = training?.Running == true
                && training.TokenSource?.IsCancellationRequested == false
                && training.Botbase?.Name == "FunSro.Training"
                && !FunSro.Core.Components.ScriptManager.Running && player.Teleportation == null
                && !player.Movement.Moving && trainingArea is { } area
                && area.Position.Region.Id == player.Position.Region.Id
                && !FunSro.Core.Client.RegionInfoManager.IsTownRegion(player.Position.Region)
                && area.Position.DistanceTo(player.Position) <= area.Radius;
            if (FunSro.Core.Components.ItemUseEvidence.BlocksTrainingSkill(server, allowStaleFellowPotion)) return false;
            if (!packet.Locked) packet.Lock();
            var bytes = packet.GetBytes();
            if (packet.Opcode != 0x7074 || bytes.Length < 2 || bytes[0] != 1 || bytes[1] != (skill == 0 ? 1 : 4))
                throw new System.ArgumentException("Execute-skill or basic attack packet required", nameof(packet));
            var run = Kernel.Bot?.TokenSource;
            if (!Admission.TryRecord(server, player, run, skill, target, duration,
                WaypointPositions.Read(player, owner), approachTarget)) return false;
            _callbacks.AddRange(callbacks);
            server.Send(packet);
            return true;
        }
    }

    internal static bool TrySendTrainingCancellation(Packet packet, AwaitCallback callback,
        Server server, FunSro.Core.Objects.Player player, System.Threading.CancellationToken cancellation)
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
        FunSro.Core.Objects.Player player, System.Threading.CancellationToken cancellation = default)
        => SendObservedItemUse(packet, owner, connection, callback, player, cancellation, null);

    public static bool SendObservedItemUse(Packet packet, Proxy owner, Server connection, AwaitCallback callback,
        FunSro.Core.Objects.Player player, System.Threading.CancellationToken cancellation, System.Func<bool> reserve)
    {
        if (packet.Opcode != 0x704C) throw new System.ArgumentException("Item-use packet required", nameof(packet));
        lock (_lock)
        {
            if (Kernel.OfflineMode || cancellation.IsCancellationRequested || !Game.Ready || player == null
                || !ReferenceEquals(Game.Player, player) || owner == null || connection == null || !ReferenceEquals(Kernel.Proxy, owner)
                || !ReferenceEquals(owner.Server, connection) || !connection.IsConnected) return false;
            // Admission and reservation share the same gate as ordinary bot item uses.
            if (FunSro.Core.Components.ItemUseEvidence.HasPending(connection) || HasOpenTrainingMovement(connection)) return false;
            if (reserve != null && !reserve()) return false;
            if (!packet.Locked) packet.Lock();
            _callbacks.Add(callback);
            FunSro.Core.Components.ItemUseEvidence.Request(connection, packet);
            connection.Send(packet);
            return true;
        }
    }

    // Call only under the existing callback/admission lock.
    private static bool HasOpenTrainingMovement(Server connection)
        => connection != null && _callbacks.Any(callback =>
            ReferenceEquals(callback.TrainingMovementOwner, connection) && !callback.IsClosed);

    internal static bool TrySendTrainingMovement(Packet packet, Proxy owner, Server connection,
        FunSro.Core.Objects.Player player, System.Threading.CancellationToken cancellation,
        AwaitCallback callback, Action prepare)
    {
        lock (_lock)
        {
            if (Kernel.OfflineMode || cancellation.IsCancellationRequested || !Game.Ready
                || player == null || !ReferenceEquals(Game.Player, player) || !ReferenceEquals(Kernel.Proxy, owner)
                || connection?.IsConnected != true || connection.IsClosing || !ReferenceEquals(owner?.Server, connection)
                || !ReferenceEquals(callback.TrainingMovementOwner, connection) || HasOpenTrainingMovement(connection)
                || player.Movement.Moving || player.InAction || player.Teleportation != null
                || HasPendingAction(connection) || ItemUseEvidence.HasPending(connection))
                return false;

            if (!packet.Locked) packet.Lock();
            prepare();
            _callbacks.Add(callback);
            try { connection.Send(packet); }
            catch (Exception ex)
            {
                // The caller must keep the movement outcome fenced if submission threw.
                Log.Fatal(ex);
            }
            return true;
        }
    }

    internal static void RemoveTrainingMovementCallback(AwaitCallback callback)
    {
        lock (_lock) _callbacks.Remove(callback);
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
    ///     Gets the handlers.
    /// </summary>
    /// <value>
    ///     The handlers.
    /// </value>
    internal static List<IPacketHandler> Handlers;

    /// <summary>
    ///     Gets the hooks.
    /// </summary>
    /// <value>
    ///     The hooks.
    /// </value>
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
                                FunSro.Core.Components.ItemUseEvidence.Request(owner.Server, packet);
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
