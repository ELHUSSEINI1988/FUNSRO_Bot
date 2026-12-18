using System;

namespace FunSro.Training.Bundle.Movement
{
    public enum RecoveryState
    {
        PendingMovement,
        InvalidSession,
        InvalidPositionEvidence,
        Cancelled,
        DeadlineExpired,
        NoSafeGeometry,
        SafeDetourAvailable,
    }

    public static class RecoveryDecision
    {
        public struct Inputs
        {
            public bool MovementSettled;
            public bool OwnershipClear;
            public bool SessionValid;
            public bool PositionValid;
            public bool Cancelled;
            public bool DeadlineExpired;
            public bool SafeRouteAvailable;
        }

        public static RecoveryState Classify(Inputs i)
        {
            if (i.Cancelled) return RecoveryState.Cancelled;
            if (!i.SessionValid) return RecoveryState.InvalidSession;
            if (!i.PositionValid) return RecoveryState.InvalidPositionEvidence;
            if (i.DeadlineExpired) return RecoveryState.DeadlineExpired;
            if (!i.MovementSettled) return RecoveryState.PendingMovement;
            if (!i.SafeRouteAvailable) return RecoveryState.NoSafeGeometry;
            if (!i.OwnershipClear) return RecoveryState.PendingMovement;
            return RecoveryState.SafeDetourAvailable;
        }
    }
}
