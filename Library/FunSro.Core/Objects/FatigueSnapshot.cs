namespace FunSro.Core.Objects;

public readonly struct FatigueSnapshot
{
    public FatigueSnapshot(FatigueBonusState state, int remainingSeconds, uint secondsSpent, byte fullExpHours, byte totalRewardHours)
    {
        State = state;
        RemainingSeconds = remainingSeconds;
        SecondsSpent = secondsSpent;
        FullExpHours = fullExpHours;
        TotalRewardHours = totalRewardHours;
    }

    public FatigueBonusState State { get; }

    public int RemainingSeconds { get; }

    public uint SecondsSpent { get; }

    public byte FullExpHours { get; }

    public byte TotalRewardHours { get; }
}
