namespace TNBot.Statistics.Stats.Calculators.Static;

internal sealed class Elixirs : IStatisticCalculator
{
    /// <inheritdoc />
    public string Name => "Elixirs";

    /// <inheritdoc />
    public string Label => StatisticsLocalization.Get("Calculators.Elixirs.Label", "Luyện kim dược nhận được");

    /// <inheritdoc />
    public StatisticsGroup Group => StatisticsGroup.Loot;

    /// <inheritdoc />
    public string ValueFormat => "{0}";

    /// <inheritdoc />
    public UpdateType UpdateType => UpdateType.Static;

    /// <inheritdoc />
    public object GetValue() => DropItemTracker.GetValue(DropItemCategory.Elixir);

    /// <inheritdoc />
    public void Reset() => DropItemTracker.Reset(DropItemCategory.Elixir);

    /// <inheritdoc />
    public void Initialize() { }
}
