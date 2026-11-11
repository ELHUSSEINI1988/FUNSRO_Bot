using System;
using System.Linq;
using System.Threading;

namespace FunSro.Core.Objects;

// Transaction planner for the existing stack-only Sort. No packets or optimistic mutation.
public static class InventoryStackSort
{
    public sealed record Slot(byte Index, uint Item, int Amount, int Maximum);
    public static string Run(Func<Slot[]> snapshot, Func<byte, byte, ushort, bool> move, Func<bool> cancelled, int capacity)
    {
        string Fingerprint(Slot[] items) => string.Join(";", items.OrderBy(s => s.Index).Select(s => $"{s.Index}:{s.Item}:{s.Amount}:{s.Maximum}"));
        var current = snapshot();
        var budget = Math.Max(1, capacity * 2); // Each merge eliminates a source or fills a destination.
        for (int step = 0; ; step++)
        {
            if (cancelled()) return "Interrupted";
            var fresh = snapshot();
            if (Fingerprint(fresh) != Fingerprint(current)) return "InventoryChanged";
            var group = fresh.Where(s => s.Maximum > 1 && s.Amount > 0 && s.Amount < s.Maximum)
                .GroupBy(s => s.Item).FirstOrDefault(g => g.Count() > 1);
            if (group == null) return "Completed";
            if (step >= budget) return "ProgressLimit";
            var pair = group.OrderBy(s => s.Index).Take(2).ToArray();
            var source = pair[0]; var target = pair[1];
            var amount = (ushort)Math.Min(source.Amount, target.Maximum - target.Amount);
            if (!move(source.Index, target.Index, amount)) return "MoveRejectedOrTimedOut";
            var expected = fresh.Where(s => s.Index != source.Index && s.Index != target.Index).ToList();
            if (source.Amount > amount) expected.Add(source with { Amount = source.Amount - amount });
            expected.Add(target with { Amount = target.Amount + amount });
            current = snapshot();
            if (Fingerprint(current) != Fingerprint(expected.ToArray())) return "ConfirmedStateMismatch";
        }
    }
}
