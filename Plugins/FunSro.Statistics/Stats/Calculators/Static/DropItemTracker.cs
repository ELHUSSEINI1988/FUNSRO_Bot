using System;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Core.Objects;

namespace FunSro.Statistics.Stats.Calculators.Static;

internal static class DropItemTracker
{
    private static readonly long[] Counters = new long[6];
    private static int _initialized;

    public static void Initialize()
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
            return;

        EventManager.SubscribeEvent("OnPickupItem", new Action<InventoryItem>(OnPickupItem));
        EventManager.SubscribeEvent("OnPartyPickItem", new Action<InventoryItem>(OnPartyPickItem));
    }

    public static long GetValue(DropItemCategory category)
        => Interlocked.Read(ref Counters[(int)category]);

    public static void Reset(DropItemCategory category)
        => Interlocked.Exchange(ref Counters[(int)category], 0L);

    private static void OnPickupItem(InventoryItem item)
        => Track(item, FunSro.Core.Components.LanguageManager.Text("Drop.Source", "character/pet pickup"));

    private static void OnPartyPickItem(InventoryItem item)
        => Track(item, FunSro.Core.Components.LanguageManager.Text("Drop.Party", "party distribution"));

    private static void Track(InventoryItem item, string source)
    {
        if (!CalculatorRegistry.IsCollecting || item?.Record == null || !TryGetCategory(item, out var category))
            return;

        Interlocked.Increment(ref Counters[(int)category]);

        var playerName = Game.Player?.Name ?? FunSro.Core.Components.LanguageManager.Text("Drop.Unknown", "Unknown");
        var realName = item.Record.GetRealName(true);
        Log.Debug(string.Format(FunSro.Core.Components.LanguageManager.Text("Drop.Log", "[Loot] {0} received [{1}]; category: {2}; source: {3}."), playerName, realName, GetCategoryName(category), source));
    }

    private static bool TryGetCategory(InventoryItem item, out DropItemCategory category)
    {
        category = DropItemCategory.Tablet;

        var record = item.Record;
        var codeName = record.CodeName ?? string.Empty;

        if (record.IsStackable &&
            ((record.TypeID3 == 11 && record.TypeID4 == 3) || codeName.IndexOf("TABLET", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            category = DropItemCategory.Tablet;
            return true;
        }

        var isElixirLike =
            (!record.IsStackable || record.TypeID3 != 10 || record.TypeID4 != 1) &&
            codeName.IndexOf("ARCHEMY_REINFORCE_RECIPE", StringComparison.OrdinalIgnoreCase) < 0 &&
            codeName.IndexOf("ELIXIR", StringComparison.OrdinalIgnoreCase) < 0;

        if (isElixirLike)
        {
            if (record.IsEquip && record.TypeID3 == 6)
                category = DropItemCategory.Weapon;
            else if (record.IsEquip && record.TypeID3 == 4)
                category = DropItemCategory.Shield;
            else if (record.IsEquip && (record.TypeID3 is >= 1 and <= 3 || record.TypeID3 is >= 9 and <= 11))
                category = DropItemCategory.Armor;
            else if (record.IsEquip && (record.TypeID3 == 5 || record.TypeID3 == 12))
                category = DropItemCategory.Accessory;
            else
                return false;

            return true;
        }

        category = DropItemCategory.Elixir;
        return true;
    }

    private static string GetCategoryName(DropItemCategory category)
        => category switch
        {
            DropItemCategory.Tablet => FunSro.Core.Components.LanguageManager.Text("Drop.Tablet", "Alchemy tablet"),
            DropItemCategory.Elixir => FunSro.Core.Components.LanguageManager.Text("Drop.Elixir", "Enhancement elixir"),
            DropItemCategory.Weapon => FunSro.Core.Components.LanguageManager.Text("Drop.Weapon", "Weapon"),
            DropItemCategory.Shield => FunSro.Core.Components.LanguageManager.Text("Drop.Shield", "Shield"),
            DropItemCategory.Armor => FunSro.Core.Components.LanguageManager.Text("Drop.Armor", "Armor"),
            DropItemCategory.Accessory => FunSro.Core.Components.LanguageManager.Text("Drop.Accessory", "Accessory"),
            _ => FunSro.Core.Components.LanguageManager.Text("Drop.Other", "Other"),
        };
}
