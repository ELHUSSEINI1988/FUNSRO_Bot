namespace FunSro.Core.Components;

// Shared, side-effect-free predicates for the existing protection handlers; never uses an item.
public static class TownReturnConditions
{
    public static bool InventoryFull(bool ready, bool running, bool enabled, bool full, bool inTown)
        => ready && running && enabled && full && !inTown;

    public static bool LowPotions(bool ready, bool running, bool enabled, bool alive, bool inTown, int amount, int threshold)
        => ready && running && enabled && alive && !inTown && amount <= threshold;
}
