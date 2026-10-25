namespace TNBot.Statistics.Stats.Calculators.Static;

internal sealed class Armors : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Armors";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Armors.Label", "Giáp nhận được");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Armor);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Armor);

    /// <inheritdoc />
    public void Initialize() { }
}
