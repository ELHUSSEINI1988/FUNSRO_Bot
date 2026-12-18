using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Skill;

namespace FunSro.Training.Bundle.Buff;

internal class BuffBundle : IBundle
{
    // A submitted self-buff without an observed registration can be retried on every reuse cycle.
    // Back off repeated submissions because each attempt can block Training for the cast timeout.
    private const long RegistrationGraceMilliseconds = 1500;

    private bool _invoked;
    private bool _buffBetweenAttacks { get; set; }
    private bool _townBuffNoticeLogged;
    private readonly Dictionary<uint, (long Since, SkillInfo Buff)> _pendingRegistration = new();
    private readonly Dictionary<uint, (long Since, int Attempts)> _unconfirmed = new();
    private readonly HashSet<uint> _unconfirmedReported = new();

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

            SettlePendingRegistrations();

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
                && !IsDeferredUnconfirmed(p)
                && !_pendingRegistration.ContainsKey(p.Id)
            );
            if (buffs == null || buffs.Count == 0)
                return;

            foreach (var buff in buffs)
            {
                if (!Game.Ready || !ReferenceEquals(player, Game.Player) || !ReferenceEquals(owner, Kernel.Proxy?.Server)
                    || run?.IsCancellationRequested == true || !ReferenceEquals(run, Kernel.Bot?.TokenSource))
                    break;
                if (Game.Player.State.LifeState != LifeState.Alive || Game.Player.HasActiveVehicle)
                    break;

                if (Game.Player.State.HasActiveBuff(buff, out _))
                    continue;

                Log.Debug($"Trying to cast buff: {buff} {buff.Record.Basic_Code}");

                // A refused submission supplies no registration evidence.
                var submitted = false;
                bool accepted;
                try
                {
                    accepted = SkillManager.TryCastBuff(buff, cancellation: run?.Token ?? default,
                        submitted: () => { submitted = true; Log.Status("Buffing"); });
                }
                finally
                {
                    if (submitted && Kernel.Bot?.Running == true && ReferenceEquals(run, Kernel.Bot.TokenSource)
                        && ReferenceEquals(player, Game.Player) && ReferenceEquals(owner, Kernel.Proxy?.Server))
                        Log.Status("Training");
                }
                if (!accepted)
                    continue;

                if (!ReferenceEquals(Game.Player, player) || !ReferenceEquals(Kernel.Proxy?.Server, owner)
                    || !ReferenceEquals(Kernel.Bot?.TokenSource, run) || run?.IsCancellationRequested != false)
                    return;

                // 0xB0BD can be handled by the buff listener a moment after the await callback
                // completes, so registration is confirmed on a later tick instead of right here.
                if (player.State.ActiveBuffs.Exists(p => p.Id == buff.Id))
                {
                    _unconfirmed.Remove(buff.Id);
                    _pendingRegistration.Remove(buff.Id);
                }
                else
                {
                    _pendingRegistration[buff.Id] = (Environment.TickCount64, buff);
                }
            }
        }
        finally
        {
            _invoked = false;
        }
    }

    private bool IsDeferredUnconfirmed(SkillInfo buff)
        => _unconfirmed.TryGetValue(buff.Id, out var state)
           && Environment.TickCount64 - state.Since < DeferralFor(state.Attempts);

    // Escalate the delay when a submitted buff repeatedly has no observed registration.
    private static long DeferralFor(int attempts) => attempts switch
    {
        <= 1 => 60_000,
        2 => 180_000,
        _ => 600_000
    };

    private void SettlePendingRegistrations()
    {
        if (_pendingRegistration.Count == 0)
            return;

        foreach (var id in _pendingRegistration.Keys.ToArray())
        {
            var (since, buff) = _pendingRegistration[id];
            if (Game.Player.State.ActiveBuffs.Exists(p => p.Id == id))
            {
                _unconfirmed.Remove(id);
                _pendingRegistration.Remove(id);
                continue;
            }

            if (Environment.TickCount64 - since < RegistrationGraceMilliseconds)
                continue;

            _pendingRegistration.Remove(id);
            MarkUnregistered(buff);
        }
    }

    private void MarkUnregistered(SkillInfo buff)
    {
        var attempts = _unconfirmed.TryGetValue(buff.Id, out var previous) ? previous.Attempts + 1 : 1;
        _unconfirmed[buff.Id] = (Environment.TickCount64, attempts);
        Log.Debug($"[Buff] unregistered id={buff.Id}; attempts={attempts}; next window={DeferralFor(attempts)}ms");
        if (_unconfirmedReported.Add(buff.Id))
            Log.Notify($"[Buff] No registration observed for '{buff.Record?.GetRealName()}' after submission; retry deferred for {DeferralFor(attempts) / 1000}s.");
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _buffBetweenAttacks = PlayerConfig.Get<bool>("FunSro.Skills.checkCastBuffsBetweenAttacks", false);
        _invoked = false;
        _townBuffNoticeLogged = false;
        _pendingRegistration.Clear();
        _unconfirmed.Clear();
        _unconfirmedReported.Clear();
    }

    public void Stop()
    {
        _invoked = false;
        _townBuffNoticeLogged = false;
        _pendingRegistration.Clear();
    }
}
