using System;

namespace FunSro.Training.Bundle.Movement
{
    public struct RecoveryOutcome
    {
        public RecoveryState State;
        public bool MovementOutstanding;
        public bool RetryPermitted;
        public string FailureEvidence;

        public static RecoveryOutcome From(RecoveryState state, bool outstanding = false,
            bool retry = false, string evidence = null)
            => new RecoveryOutcome
            {
                State = state,
                MovementOutstanding = outstanding,
                RetryPermitted = retry,
                FailureEvidence = evidence,
            };
    }
}
