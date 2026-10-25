namespace TNBot.Statistics.Stats.Calculators.Static;

internal sealed class Shields : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Shields";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Shields.Label", "Khiên nhận được");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Shield);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Shield);

    /// <inheritdoc />
    public void Initialize() { }
}
