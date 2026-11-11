using FunSro.Core.Objects;

namespace FunSro.Lure.Components;

/// <summary>
///     A single "pause luring when more than N monsters of this rarity are around" rule.
/// </summary>
internal sealed class MonsterStopRule
{
    public bool Enabled { get; set; } = true;

    public MonsterRarity Rarity { get; set; }

    public int Count { get; set; } = 1;
}
