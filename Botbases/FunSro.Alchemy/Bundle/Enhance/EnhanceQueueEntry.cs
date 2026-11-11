using FunSro.Core.Objects;

namespace FunSro.Alchemy.Bundle.Enhance;

/// <summary>
///     A single item in the enhancement queue.
/// </summary>
internal sealed class EnhanceQueueEntry
{
    public InventoryItem Item { get; set; }

    public byte InventorySlot { get; set; }

    public uint ItemId { get; set; }

    public byte TargetLevel { get; set; }

    public EnhanceQueueStatus Status { get; set; }

    public string Detail { get; set; } = string.Empty;
}
