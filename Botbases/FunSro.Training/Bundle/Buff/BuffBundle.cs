using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Buff;

internal class BuffBundle : IBundle
{
    private bool _invoked;
    private bool _buffBetweenAttacks { get; set; }
    private bool _townBuffNoticeLogged;

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (_invoked)
            return;

        if ((Game.Player.Untouchable || Game.Player.InAction) && !_buffBetweenAttacks)
            return;
        if ((Game.Player.Untouchable || Game.Player.Berzerking) && _buffBetweenAttacks)
            return;
        var player = Game.Player;
        var owner = Kernel.Proxy?.Server;
        var run = Kernel.Bot?.TokenSource;

        try
        {
            _invoked = true;

            /*
             * #377
             * I think the bug now fixed but As a precaution, I find it appropriate to keep this solution here.
             * If the last fix is working, I will remove this code block from here in v2.4
             * Temporary fixer:
             * Issue: Sometimes the buffs dont removing with token from the active buffs list
             *      Problems:
             *          ActionBuffRemoveResponse:0xb072 does not calling
             *          There have another opcode for remove buff with token
             */
            foreach (
                var buff in SkillManager.Buffs.Union(new[] { SkillManager.ImbueSkill, SkillManager.ResurrectionSkill })
            )
            {
                if (buff == null)
                    continue;

                var isActive = Game.Player.State.HasActiveBuff(buff, out var info);
                if (isActive && buff.IsBugged && info.IsBugged)
                {
                    //#377 bug detected!
                    Log.Notify($"[#377] The buff [{buff.Token}-{buff.Record?.GetRealName()}] expired");

                    EventManager.FireEvent("OnRemoveBuff", buff);

                    var playerSkill = Game.Player.Skills.GetSkillInfoById(buff.Id);
                    playerSkill?.Reset();
                    Game.Player.State.TryRemoveActiveBuff(info.Token, out _);
                }
            }

            var inTown = TownBuffPolicy.IsInTown();
            var castAllBuffsInTowns = TownBuffPolicy.CastAllBuffsInTowns;

            if (inTown && !castAllBuffsInTowns)
            {
                if (!_townBuffNoticeLogged)
                {
                    _townBuffNoticeLogged = true;
                    Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.BuffBundle.f634ea7261", "[Town] Movement-speed buffs only; skipping other buffs."));
                }
            }
            else
            {
                _townBuffNoticeLogged = false;
            }

            var buffs = SkillManager.Buffs.FindAll(p =>
                !Game.Player.State.HasActiveBuff(p, out _)
                && p.CanBeCasted
                && (!inTown || TownBuffPolicy.IsAllowedInTown(p, castAllBuffsInTowns))
            );
            if (buffs == null || buffs.Count == 0)
                return;

            Log.Status("Buffing");

            foreach (var buff in buffs)
            {
                if (!Game.Ready || !ReferenceEquals(player, Game.Player) || !ReferenceEquals(owner, Kernel.Proxy?.Server)
                    || run?.IsCancellationRequested == true || !ReferenceEquals(run, Kernel.Bot?.TokenSource))
                    break;
                if (Game.Player.State.LifeState != LifeState.Alive || Game.Player.HasActiveVehicle)
                    break;

                if (Game.Player.State.HasActiveBuff(buff, out _) && !buff.HasCooldown)
                    break;

                Log.Debug($"Trying to cast buff: {buff} {buff.Record.Basic_Code}");

                buff.Cast(buff: true);
            }
        }
        finally
        {
            _invoked = false;
        }
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _buffBetweenAttacks = PlayerConfig.Get<bool>("FunSro.Skills.checkCastBuffsBetweenAttacks", false);
        _invoked = false;
        _townBuffNoticeLogged = false;
    }

    public void Stop()
    {
        _invoked = false;
        _townBuffNoticeLogged = false;
    }
}
