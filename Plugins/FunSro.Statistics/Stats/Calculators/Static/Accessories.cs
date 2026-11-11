namespace FunSro.Statistics.Stats.Calculators.Static;

internal sealed class Accessories : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Accessories";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Accessories.Label", "Accessories looted");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Accessory);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Accessory);

    /// <inheritdoc />
    public void Initialize() { }
}
