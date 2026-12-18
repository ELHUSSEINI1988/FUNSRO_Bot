using System;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Loop
{
    public static class ArrivalDecision
    {
        public enum Mode { StrictVerified, NativeEstimated }
        public enum SampleSource { B021Acceptance, ConfirmedPhysical, EstimatedModel }

        public struct Inputs
        {
            public Mode WalkingMode;
            public int CurrentRegionId;
            public int ConfiguredRegionId;
            public Position Center;
            public double Radius;
            public Position Position;
            public SampleSource Source;
            public long SampleAgeMs;
            public long MaxSampleAgeMs;
            public bool SessionMatches;
            public bool MovementStopped;
            public bool MovementOwnershipClear;
            public bool SettlementEvidenceAvailable;
            public bool MovementAcknowledged;
            public bool NativeMovementIdle;
            public bool ActorSessionConnectionValid;
            public bool RouteGeometryValidated;
            public bool TerminalApproachGeometryValidated;
            public bool NoUnresolvedAction;
            public bool NoContradictoryServerEvidence;
        }

        public static bool IsAccepted(Inputs i)
        {
            if (!i.SessionMatches) return false;
            if (i.CurrentRegionId != i.ConfiguredRegionId) return false;
            if (i.SampleAgeMs < 0 || i.SampleAgeMs > i.MaxSampleAgeMs) return false;
            if (i.ConfiguredRegionId == 0) return false;
            if (!double.IsFinite(i.Radius) || i.Radius < 0) return false;
            var distance = i.Position.DistanceTo(i.Center);
            if (!double.IsFinite(distance) || distance > i.Radius) return false;
            if (i.Source == SampleSource.B021Acceptance) return false;
            if (!i.MovementStopped) return false;
            if (!i.MovementOwnershipClear) return false;

            if (i.Source == SampleSource.ConfirmedPhysical)
                return i.SettlementEvidenceAvailable;

            if (i.Source != SampleSource.EstimatedModel || i.WalkingMode != Mode.NativeEstimated)
                return false;

            return i.MovementAcknowledged
                && i.NativeMovementIdle
                && i.ActorSessionConnectionValid
                && i.RouteGeometryValidated
                && i.TerminalApproachGeometryValidated
                && i.NoUnresolvedAction
                && i.NoContradictoryServerEvidence;
        }

        // An empty route is not movement evidence. It may only conclude from an already
        // accepted terminal decision; callers must not dispatch a substitute/zero-distance move.
        public static bool IsAcceptedWithoutMovementDispatch(int plannedWaypointCount, Inputs i)
            => plannedWaypointCount == 0 && IsAccepted(i);
    }
}
