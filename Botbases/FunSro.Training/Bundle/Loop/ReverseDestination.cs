namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Destination used by the reverse (walk back) logic of the training loop.
/// </summary>
public enum ReverseDestination : byte
{
    LastRecallPosition = 2,
    LastDeathPosition = 3,
}
