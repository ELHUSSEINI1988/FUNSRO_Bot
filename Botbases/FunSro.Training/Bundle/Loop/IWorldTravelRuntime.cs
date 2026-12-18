using System;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Narrow runtime boundary for <see cref="WorldNavigationExecutor" />. It exposes only
///     the external state and I/O the production executor needs so the executor's own
///     control flow (step selection, session validation, fee/preflight policy, teleport
///     transition verification and completion) can be exercised without a live game.
///
///     Pathfinding, waypoint ordering and the transition/arrival decisions stay in the
///     production executor. Only game I/O (movement submission, walk-script execution,
///     NPC select and teleport packet exchange) is delegated here.
/// </summary>
internal interface IWorldTravelRuntime
{
    bool Offline { get; }
    string Actor { get; }
    bool Current { get; }
    bool Ready { get; }
    Position PlayerPosition { get; }
    Position MovementSource { get; }
    bool PlayerMoving { get; }
    ulong PlayerGold { get; }
    bool PlayerInAction { get; }
    bool HasPendingItemUse { get; }
    object Server { get; }
    int IntConfig(string key, int fallback);
    bool BoolConfig(string key, bool fallback);

    /// <summary>Stops existing movement and dismounts if required, before a strict walk.</summary>
    bool PrepareFootTravel(out string error);

    /// <summary>
    ///     Executes a single walking segment (production: re-plan + validated world walk).
    ///     Returns false with an error when the segment was cancelled or failed.
    /// </summary>
    bool RunWalkSegment(Position from, Position to, out string error);

    /// <summary>Looks up and selects the native NPC for a teleport link.</summary>
    bool TrySelectNpc(RefTeleportLink link, out string error);

    /// <summary>Builds and submits the native teleport packet (no arrival decision here).</summary>
    void SendTeleportPacket(RefTeleportLink link);

    /// <summary>Waits for the teleport response and reads the observed arrival state.</summary>
    TeleportOutcome AwaitTeleport(long before, Func<long> serial);
}

internal struct TeleportOutcome
{
    public bool Completed;
    public bool Cancelled;
    public bool SerialAdvanced;
    public bool Ready;
    public Position ArrivalPosition;
    public string Actor;
}
