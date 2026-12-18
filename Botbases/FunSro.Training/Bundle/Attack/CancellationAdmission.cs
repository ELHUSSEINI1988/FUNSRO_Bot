using System;

namespace FunSro.Training.Bundle.Attack
{
    public enum CancellationDecision
    {
        SkipDeadTarget,
        ValidCancellation,
        AlreadyCancelled,
        PendingCancellation,
        InvalidOwnership,
        SessionChanged,
        ManualStop,
    }

    public static class CancellationAdmission
    {
        public struct Inputs
        {
            public bool OldTargetAlive;
            public bool OldTargetSpawned;
            public bool ActionPending;
            public bool AlreadyCancelled;
            public bool CancellationPending;
            public bool OwnershipValid;
            public bool SessionMatches;
            public bool ManualStop;
        }

        public static CancellationDecision Decide(Inputs i)
        {
            if (i.ManualStop) return CancellationDecision.ManualStop;
            if (!i.SessionMatches) return CancellationDecision.SessionChanged;
            if (!i.OldTargetAlive || !i.OldTargetSpawned) return CancellationDecision.SkipDeadTarget;
            if (i.AlreadyCancelled) return CancellationDecision.AlreadyCancelled;
            if (i.CancellationPending) return CancellationDecision.PendingCancellation;
            if (!i.OwnershipValid) return CancellationDecision.InvalidOwnership;
            if (!i.ActionPending) return CancellationDecision.AlreadyCancelled;
            return CancellationDecision.ValidCancellation;
        }
    }
}
