using System.Collections.Generic;
using System.IO;
using System.Linq;
using TNBot.Core;

namespace TNBot.Trade.Components;

internal static class TradeConfig
{
    public static string TracePlayerName
    {
        get => PlayerConfig.Get("TNBot.Trade.TracePlayerName", "");
        set => PlayerConfig.Set("TNBot.Trade.TracePlayerName", value);
    }

    public static bool TracePlayer
    {
        get => PlayerConfig.Get("TNBot.Trade.TracePlayer", false);
        set => PlayerConfig.Set("TNBot.Trade.TracePlayer", value);
    }

    public static bool MountTransport
    {
        get => PlayerConfig.Get("TNBot.Trade.MountTransport", false);
        set => PlayerConfig.Set("TNBot.Trade.MountTransport", value);
    }

    public static bool UseRouteScripts
    {
        get => PlayerConfig.Get("TNBot.Trade.UseRouteScripts", true);
        set => PlayerConfig.Set("TNBot.Trade.UseRouteScripts", value);
    }

    public static int SelectedRouteListIndex
    {
        get => PlayerConfig.Get("TNBot.Trade.SelectedRouteListIndex", 0);
        set => PlayerConfig.Set("TNBot.Trade.SelectedRouteListIndex", value);
    }

    public static bool RunTownScript
    {
        get => PlayerConfig.Get("TNBot.Trade.RunTownScript", false);
        set => PlayerConfig.Set("TNBot.Trade.RunTownScript", value);
    }

    public static bool WaitForHunter
    {
        get => PlayerConfig.Get("TNBot.Trade.WaitForHunter", false);
        set => PlayerConfig.Set("TNBot.Trade.WaitForHunter", value);
    }

    public static bool AttackThiefPlayers
    {
        get => PlayerConfig.Get("TNBot.Trade.AttackThiefPlayers", false);
        set => PlayerConfig.Set("TNBot.Trade.AttackThiefPlayers", value);
    }

    public static bool AttackThiefNpcs
    {
        get => PlayerConfig.Get("TNBot.Trade.AttackThiefNpcs", false);
        set => PlayerConfig.Set("TNBot.Trade.AttackThiefNpcs", value);
    }

    public static bool CastBuffs
    {
        get => PlayerConfig.Get("TNBot.Trade.CastBuffs", false);
        set => PlayerConfig.Set("TNBot.Trade.CastBuffs", value);
    }

    public static bool CounterAttack
    {
        get => PlayerConfig.Get("TNBot.Trade.CounterAttack", false);
        set => PlayerConfig.Set("TNBot.Trade.CounterAttack", value);
    }

    public static bool ProtectTransport
    {
        get => PlayerConfig.Get("TNBot.Trade.ProtectTransport", false);
        set => PlayerConfig.Set("TNBot.Trade.ProtectTransport", value);
    }

    public static bool BuyGoods
    {
        get => PlayerConfig.Get("TNBot.Trade.BuyGoods", true);
        set => PlayerConfig.Set("TNBot.Trade.BuyGoods", value);
    }

    public static bool SellGoods
    {
        get => PlayerConfig.Get("TNBot.Trade.SellGoods", true);
        set => PlayerConfig.Set("TNBot.Trade.SellGoods", value);
    }

    public static int BuyGoodsQuantity
    {
        get => PlayerConfig.Get("TNBot.Trade.BuyGoodsQuantity", 0);
        set => PlayerConfig.Set("TNBot.Trade.BuyGoodsQuantity", value);
    }

    public static int MaxTransportDistance
    {
        get => PlayerConfig.Get("TNBot.Trade.MaxTransportDistance", 15);
        set => PlayerConfig.Set("TNBot.Trade.MaxTransportDistance", value == 0 ? 1 : value);
    }

    public static List<string> RouteScriptList
    {
        get
        {
            var result = PlayerConfig.GetArray<string>("TNBot.Trade.RouteScriptList", ';').ToList();

            if (!result.Contains("Default"))
                result.Add("Default");

            return result;
        }
        set => PlayerConfig.SetArray("TNBot.Trade.RouteScriptList", value, ";");
    }

    public static Dictionary<string, List<string>> RouteScripts
    {
        get
        {
            var result = new Dictionary<string, List<string>>(16);

            foreach (var scriptList in RouteScriptList)
            {
                var scripts =
                    PlayerConfig
                        .GetArray<string>($"TNBot.Trade.RouteScriptList.{scriptList}")
                        .Where(File.Exists)
                        .ToList()
                    ?? new List<string>();

                result.Add(scriptList, scripts);
            }

            return result;
        }
        set
        {
            foreach (var scriptList in value)
                PlayerConfig.SetArray($"TNBot.Trade.RouteScriptList.{scriptList.Key}", scriptList.Value);

            RouteScriptList = value.Keys.ToList();
        }
    }
}
