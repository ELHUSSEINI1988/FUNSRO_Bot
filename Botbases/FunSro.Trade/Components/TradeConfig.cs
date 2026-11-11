using System.Collections.Generic;
using System.IO;
using System.Linq;
using FunSro.Core;

namespace FunSro.Trade.Components;

internal static class TradeConfig
{
    public static string TracePlayerName
    {
        get => PlayerConfig.Get("FunSro.Trade.TracePlayerName", "");
        set => PlayerConfig.Set("FunSro.Trade.TracePlayerName", value);
    }

    public static bool TracePlayer
    {
        get => PlayerConfig.Get("FunSro.Trade.TracePlayer", false);
        set => PlayerConfig.Set("FunSro.Trade.TracePlayer", value);
    }

    public static bool MountTransport
    {
        get => PlayerConfig.Get("FunSro.Trade.MountTransport", false);
        set => PlayerConfig.Set("FunSro.Trade.MountTransport", value);
    }

    public static bool UseRouteScripts
    {
        get => PlayerConfig.Get("FunSro.Trade.UseRouteScripts", true);
        set => PlayerConfig.Set("FunSro.Trade.UseRouteScripts", value);
    }

    public static int SelectedRouteListIndex
    {
        get => PlayerConfig.Get("FunSro.Trade.SelectedRouteListIndex", 0);
        set => PlayerConfig.Set("FunSro.Trade.SelectedRouteListIndex", value);
    }

    public static bool RunTownScript
    {
        get => PlayerConfig.Get("FunSro.Trade.RunTownScript", false);
        set => PlayerConfig.Set("FunSro.Trade.RunTownScript", value);
    }

    public static bool WaitForHunter
    {
        get => PlayerConfig.Get("FunSro.Trade.WaitForHunter", false);
        set => PlayerConfig.Set("FunSro.Trade.WaitForHunter", value);
    }

    public static bool AttackThiefPlayers
    {
        get => PlayerConfig.Get("FunSro.Trade.AttackThiefPlayers", false);
        set => PlayerConfig.Set("FunSro.Trade.AttackThiefPlayers", value);
    }

    public static bool AttackThiefNpcs
    {
        get => PlayerConfig.Get("FunSro.Trade.AttackThiefNpcs", false);
        set => PlayerConfig.Set("FunSro.Trade.AttackThiefNpcs", value);
    }

    public static bool CastBuffs
    {
        get => PlayerConfig.Get("FunSro.Trade.CastBuffs", false);
        set => PlayerConfig.Set("FunSro.Trade.CastBuffs", value);
    }

    public static bool CounterAttack
    {
        get => PlayerConfig.Get("FunSro.Trade.CounterAttack", false);
        set => PlayerConfig.Set("FunSro.Trade.CounterAttack", value);
    }

    public static bool ProtectTransport
    {
        get => PlayerConfig.Get("FunSro.Trade.ProtectTransport", false);
        set => PlayerConfig.Set("FunSro.Trade.ProtectTransport", value);
    }

    public static bool BuyGoods
    {
        get => PlayerConfig.Get("FunSro.Trade.BuyGoods", true);
        set => PlayerConfig.Set("FunSro.Trade.BuyGoods", value);
    }

    public static bool SellGoods
    {
        get => PlayerConfig.Get("FunSro.Trade.SellGoods", true);
        set => PlayerConfig.Set("FunSro.Trade.SellGoods", value);
    }

    public static int BuyGoodsQuantity
    {
        get => PlayerConfig.Get("FunSro.Trade.BuyGoodsQuantity", 0);
        set => PlayerConfig.Set("FunSro.Trade.BuyGoodsQuantity", value);
    }

    public static int MaxTransportDistance
    {
        get => PlayerConfig.Get("FunSro.Trade.MaxTransportDistance", 15);
        set => PlayerConfig.Set("FunSro.Trade.MaxTransportDistance", value == 0 ? 1 : value);
    }

    public static List<string> RouteScriptList
    {
        get
        {
            var result = PlayerConfig.GetArray<string>("FunSro.Trade.RouteScriptList", ';').ToList();

            if (!result.Contains("Default"))
                result.Add("Default");

            return result;
        }
        set => PlayerConfig.SetArray("FunSro.Trade.RouteScriptList", value, ";");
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
                        .GetArray<string>($"FunSro.Trade.RouteScriptList.{scriptList}")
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
                PlayerConfig.SetArray($"FunSro.Trade.RouteScriptList.{scriptList.Key}", scriptList.Value);

            RouteScriptList = value.Keys.ToList();
        }
    }
}
