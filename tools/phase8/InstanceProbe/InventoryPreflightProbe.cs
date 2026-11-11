using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using FunSro.Core.Objects;

namespace InstanceProbe;

// Read-only exported-snapshot audit. The native planner runs against a private copy, never a transport.
internal static class InventoryPreflightProbe
{
    private sealed record Row(int Slot, uint ItemId, int Count, int MaxStack);

    public static int Run(string[] args)
    {
        if (args.Length != 4) throw new ArgumentException("inventory-preflight <snapshot.json> <report.json> <minimum-slot> <capacity>");
        int minimum = int.Parse(args[2]), capacity = int.Parse(args[3]);
        if (minimum < 0 || capacity > 256 || capacity <= minimum) throw new ArgumentException("Invalid inventory bounds.");
        var rows = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(args[0]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Missing inventory rows.");
        if (rows.Any(r => r == null || r.Slot < minimum || r.Slot >= capacity || r.ItemId == 0
            || r.MaxStack < 1 || r.MaxStack > ushort.MaxValue || r.Count < 1 || r.Count > r.MaxStack)
            || rows.Select(r => r.Slot).Distinct().Count() != rows.Length
            || rows.GroupBy(r => r.ItemId).Any(g => g.Select(r => r.MaxStack).Distinct().Count() != 1))
            throw new InvalidDataException("Invalid slot, ItemID, amount or inconsistent reference stack limit; no operation proposed.");

        var working = rows.Select(r => new InventoryStackSort.Slot((byte)r.Slot, r.ItemId, r.Count, r.MaxStack)).ToList();
        var operations = new List<object>();
        var outcome = InventoryStackSort.Run(() => working.ToArray(), (source, destination, amount) =>
        {
            var a = working.Single(r => r.Index == source);
            var b = working.Single(r => r.Index == destination);
            operations.Add(new { source, destination, itemId = a.Item, amount });
            working.Remove(a); working.Remove(b);
            if (a.Amount > amount) working.Add(a with { Amount = a.Amount - amount });
            working.Add(b with { Amount = b.Amount + amount });
            return true;
        }, () => false, capacity - minimum);
        var totals = rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Sum(r => (long)r.Count));
        bool conserved = working.GroupBy(r => r.Item).All(g => totals[g.Key] == g.Sum(r => (long)r.Amount));
        if (outcome != "Completed" || !conserved) throw new InvalidDataException("Planner could not validate the snapshot.");
        var report = new
        {
            status = operations.Count == 0 ? "NoEligibleStacks" : "EligibleCandidatesAwaitingFreshLivePreflightAndApproval",
            source = Path.GetFullPath(args[0]), snapshotTime = "Not established by file timestamp",
            occupiedSlots = rows.Length, proposedMoves = operations, quantityConservedInSimulation = conserved,
            movesSent = 0, serverConfirmations = 0, liveMergeVerified = false, permissionToExecute = false,
            compatibility = "Same native ItemID and stack limit only; hidden item restrictions and server acceptance are not proven by an export."
        };
        File.WriteAllText(args[1], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"INVENTORY_PREFLIGHT {report.status}; proposed={operations.Count}; sent=0; live proof=false");
        return 0;
    }
}
