namespace FunSro.Statistics.Stats.Calculators.Static;

internal sealed class Tablets : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Tablets";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Tablets.Label", "Alchemy tablets looted");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Tablet);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Tablet);

    /// <inheritdoc />
    public void Initialize() { }
}
