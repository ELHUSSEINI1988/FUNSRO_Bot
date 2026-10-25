namespace TNBot.Statistics.Stats.Calculators.Static;

internal sealed class Weapons : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Weapons";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Weapons.Label", "Vũ khí nhận được");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Weapon);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Weapon);

    /// <inheritdoc />
    public void Initialize() { }
}
