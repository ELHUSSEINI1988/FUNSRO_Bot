using System;

namespace FunSro.Training.Bundle.Target
{
    public static class CorridorAdmission
    {
        public struct FailedApproach
        {
            public uint MonsterId;
            public int RegionId;
            public double TargetX;
            public double TargetY;
            public int SessionGeneration;
            public string ApproachKey;
            public long FailedAt;
            public bool HasNewEvidence;
        }

        public static bool IsExcluded(FailedApproach failed, uint candidateMonster, int candidateRegion,
            double candidateX, double candidateY, int currentSession, bool hasNewEvidence)
        {
            if (failed.SessionGeneration != currentSession) return false;
            if (failed.MonsterId != candidateMonster) return false;
            if (failed.RegionId != candidateRegion) return false;
            if (Math.Abs(failed.TargetX - candidateX) > 0.5 || Math.Abs(failed.TargetY - candidateY) > 0.5) return false;
            if (failed.ApproachKey == null) return false;
            if (hasNewEvidence || failed.HasNewEvidence) return false;
            return true;
        }
    }
}
