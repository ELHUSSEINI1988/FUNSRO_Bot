using System;
using System.Collections.Generic;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Inventory.Subscriber;

internal class UseItemAtTrainplaceSubscriber
{
    private static readonly List<string> _blacklistedItems = new();
    private static long _lastTick;
    private static int _busy;
    private static object _itemUseOwner;
    private static long _nextItemUseTick;

    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnTick", OnTick);
    }

    private static void OnTick()
    {
        if (System.Threading.Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        try { UseConfiguredItems(); }
        finally { System.Threading.Volatile.Write(ref _busy, 0); }
    }

    private static void UseConfiguredItems()
    {
        var bot = Kernel.Bot;
        if (!Game.Ready || Game.Player == null || bot?.TrainingActionsAllowed != true) return;
        var player = Game.Player; var server = Kernel.Proxy?.Server;
        if (!ReferenceEquals(_itemUseOwner, server))
        { _itemUseOwner = server; _nextItemUseTick = 0; }
        if (Environment.TickCount64 < _nextItemUseTick) return;
        var cancellation = bot.TokenSource?.Token ?? default;
        //Retry blacklisted items after 5 minutes
        if (Environment.TickCount64 - _lastTick >= 300000)
        { _blacklistedItems.Clear(); _lastTick = Environment.TickCount64; }

        if (!Kernel.Bot.Running || Kernel.Bot.Botbase.Area.Position.Region == 0)
            return;

        //Only at training place
        if (Kernel.Bot.Botbase.Area.Position.DistanceToPlayer() > 100)
            return;

        var itemsToUse = PlayerConfig.GetArray<string>("FunSro.Inventory.ItemsAtTrainplace");

        foreach (var item in itemsToUse)
        {
            if (!Game.Ready || Kernel.Bot?.Running != true || !ReferenceEquals(player, Game.Player)
                || !ReferenceEquals(server, Kernel.Proxy?.Server) || player.InAction
                || FunSro.Core.Components.ItemUseEvidence.HasPending(server)) return;
            if (_blacklistedItems.Contains(item))
                continue;

            var invItem = Game.Player.Inventory.GetItem(item);
            if (invItem == null)
                continue;

            var nativeSkill = invItem.GetRefSkill();
            var lastResponse = FunSro.Core.Components.ItemUseEvidence.LastResponseTick(server);
            if (nativeSkill != null && Environment.TickCount64 - lastResponse < Math.Max(0, nativeSkill.Action_ReuseDelay)) return;
            if (invItem.ItemSkillInUse)
                continue;

            var accepted = invItem.UseTrainingItem(bot, cancellation, out var attempt);
            if (attempt != null) Log.Notify($"Use [{invItem.Record.GetRealName()}] at training place");
            if (accepted)
            {
                // An item ACK is not permission to cast the next scroll in the same tick.
                // Respect the native skill reuse interval; do not guess a fixed sleep.
                var skill = invItem.GetRefSkill();
                var interval = skill == null ? 0L : Math.Max((long)skill.Action_ReuseDelay,
                    (long)skill.Action_PreparingTime + skill.Action_CastingTime + skill.Action_ActionDuration);
                _nextItemUseTick = Environment.TickCount64 + Math.Max(0L, interval);
                Log.Debug($"[TrainingItems] Accepted slot={invItem.Slot}; nativeReuseMs={interval}; next item deferred to a later tick.");
                return;
            }

            // A competing/native unknown use is deferred, not falsely blacklisted or retried.
            if (attempt == null || attempt.Outcome != ItemUseOutcome.Rejected) return;

            //e.g. overlapping with another buff
            _blacklistedItems.Add(invItem.Record.CodeName);

            Log.Warn(
                $"Can not use item [{invItem.Record.GetRealName()}] at training place. Blacklisting it for 5 minutes before next try."
            );
            return; // One terminal rejection per tick; do not burst through all configured scrolls.
        }
    }
}
