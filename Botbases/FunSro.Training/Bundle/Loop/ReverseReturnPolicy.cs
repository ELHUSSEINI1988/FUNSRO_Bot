using FunSro.Core.Components;

namespace FunSro.Training.Bundle.Loop;

public enum ReverseProgress { None, Waiting, Unknown, Unavailable, Arrived, TransferredOutsideArea, NewSession }
public enum ReturnRouteChoice { Reverse, AutomaticWalk, ManualWalk, Blocked, Waiting }

// One submitted use survives Stop/timeout. Only correlated rejection, actual transfer,
// or a fresh ready connection may resolve it; elapsed time never authorizes walking.
public sealed class ReverseReturnPolicy
{
    private readonly object _sync = new();
    private ItemUseEvidence.Attempt _attempt;
    private object _owner;
    private long _started, _teleportSerial;
    public bool Pending { get { lock (_sync) return _attempt != null; } }
    public void Begin(ItemUseEvidence.Attempt attempt, object owner, long now, long teleportSerial)
    {
        lock (_sync)
        {
        if (Pending) throw new System.InvalidOperationException("Reverse use already unresolved");
        _attempt = attempt; _owner = owner; _started = now; _teleportSerial = teleportSerial;
        }
    }
    public ReverseProgress Observe(object owner, long now, long teleportSerial, bool ready, bool teleporting,
        bool consumedExactlyOne, bool inventoryUnchanged, bool inArea)
    {
        lock (_sync)
        {
        if (!Pending) return ReverseProgress.None;
        if (!ReferenceEquals(owner, _owner))
        {
            if (!ready) return ReverseProgress.Waiting;
            Clear(); return ReverseProgress.NewSession;
        }
        if (!ready || teleporting) return now - _started >= 20000 ? ReverseProgress.Unknown : ReverseProgress.Waiting;
        var transferred = teleportSerial > _teleportSerial;
        if (transferred && consumedExactlyOne && _attempt.Outcome != ItemUseOutcome.Rejected)
        { ItemUseEvidence.ConfirmTransferredUse(owner, _attempt); Clear(); return inArea ? ReverseProgress.Arrived : ReverseProgress.TransferredOutsideArea; }
        if ((_attempt.Outcome is ItemUseOutcome.Rejected or ItemUseOutcome.NotSent) && !transferred && inventoryUnchanged)
        { Clear(); return ReverseProgress.Unavailable; }
        return now - _started >= 20000 ? ReverseProgress.Unknown : ReverseProgress.Waiting;
        }
    }
    private void Clear() { _attempt = null; _owner = null; }
    public static ReturnRouteChoice Choose(bool reverse, bool automatic, bool manual, bool pending, bool attempted)
    {
        if (pending) return ReturnRouteChoice.Waiting;
        if (reverse && !attempted) return ReturnRouteChoice.Reverse;
        if (automatic) return ReturnRouteChoice.AutomaticWalk;
        if (manual) return ReturnRouteChoice.ManualWalk;
        return ReturnRouteChoice.Blocked;
    }
}
