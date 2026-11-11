using System;
namespace FunSro.Core.Components;

// Drives the existing acknowledged purchase operation; never mutates inventory optimistically.
public static class ShoppingSupply
{
    public static string Run(int desired, int maximumStack, Func<int> amount,
        Func<int, bool> purchase, Func<bool> cancelled, Func<bool> full, int operationLimit = 256)
    {
        if (desired < 0 || maximumStack < 1 || maximumStack > ushort.MaxValue || operationLimit < 1)
            return "InvalidPlan";
        for (int operation = 0; ; operation++)
        {
            if (cancelled()) return "Interrupted";
            int before = amount();
            if (before < 0) return "InvalidInventory";
            if (before >= desired) return "Completed";
            if (full()) return "InventoryFull";
            if (operation >= operationLimit) return "ProgressLimit";
            int step = (int)Math.Min((long)desired - before, maximumStack);
            if (!purchase(step)) return "PurchaseNotConfirmed";
            if (cancelled()) return "Interrupted";
            int after = amount();
            if (after == before) return "PurchaseNotConfirmed";
            if ((long)after != (long)before + step) return "UnexpectedInventoryChange";
        }
    }
}
