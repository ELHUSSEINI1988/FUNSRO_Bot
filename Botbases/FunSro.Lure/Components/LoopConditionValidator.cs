using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Lure.Components;

internal class LoopConditionValidator
{
    private const int MonsterScanRadius = 15;
    private const long ResumeStabilityDelayMs = 2000;

    private static bool _monsterPaused;
    private static long? _belowThresholdSince;

    /// <summary>
    ///     Clears the pause state of the monster rules.
    /// </summary>
    public static void Reset()
    {
        _monsterPaused = false;
        _belowThresholdSince = null;
    }

    public static string CheckLoopConditions()
    {
        if (Game.Player.State.LifeState == LifeState.Dead)
            return "[Lure] Pausing lure bot because the player is dead.";

        if (!CheckNumPartyMember())
            return $"[Lure] Pausing lure bot because there are less than {LureConfig.NumPartyMember} in the party.";

        if (!CheckNumPartyMemberDead())
            return $"[Lure] Pausing lure bot because there more than {LureConfig.NumPartyMemberDead} people in the party are dead.";

        if (!CheckNumPartyMembersOnSpot())
            return $"[Lure] Pausing lure bot because there are less than {LureConfig.NumPartyMembersOnSpot} party members on the spot.";

        return CheckMonsterRules();
    }

    private static bool CheckNumPartyMember()
    {
        if (!LureConfig.StopIfNumPartyMember)
            return true;

        //Skip check if player is not in a pt.
        if (Game.Party == null || Game.Party.Members == null)
            return true;

        return Game.Party.Members.Count > LureConfig.NumPartyMember;
    }

    private static bool CheckNumPartyMemberDead()
    {
        if (!LureConfig.StopIfNumPartyMemberDead)
            return true;

        //Skip check if player is not in a pt.
        if (Game.Party == null || Game.Party.Members == null)
            return true;

        return Game.Party.Members.Count(p => p.Player != null && p.Player.State.LifeState == LifeState.Dead)
            < LureConfig.NumPartyMemberDead;
    }

    private static bool CheckNumPartyMembersOnSpot()
    {
        if (!LureConfig.StopIfNumPartyMembersOnSpot)
            return true;

        //Skip check if player is not in a pt.
        if (Game.Party == null || Game.Party.Members == null)
            return true;

        return Game.Party.Members.Count(p =>
                (
                    p.Player?.Movement.Source.DistanceTo(LureConfig.Area.Position)
                    ?? p.Position.DistanceTo(LureConfig.Area.Position)
                ) < 100
            ) > LureConfig.NumPartyMembersOnSpot;
    }

    /// <summary>
    ///     Evaluates all configured <see cref="MonsterStopRule" /> entries against the monsters around the lure center.
    ///     A short stabilization window prevents the bot from flipping between pause and resume states.
    /// </summary>
    private static string CheckMonsterRules()
    {
        if (!LureConfig.StopIfNumMonsterType)
        {
            Reset();
            return null;
        }

        var center = LureConfig.Area.Position;

        SpawnManager.TryGetEntities<SpawnedMonster>(
            monster => monster.State.LifeState == LifeState.Alive && monster.Position.DistanceTo(center) <= MonsterScanRadius,
            out var monsters
        );

        var countsByRarity = (monsters ?? Enumerable.Empty<SpawnedMonster>())
            .GroupBy(monster => monster.Rarity)
            .ToDictionary(group => group.Key, group => group.Count());

        foreach (var rule in LureConfig.MonsterStopRules)
        {
            if (rule == null || !rule.Enabled || rule.Count < 1)
                continue;

            if (!countsByRarity.TryGetValue(rule.Rarity, out var count) || count < rule.Count)
                continue;

            _monsterPaused = true;
            _belowThresholdSince = null;

            var rarityKey = rule.Rarity == MonsterRarity.EliteStrong ? "Strong" : rule.Rarity.ToString();
            var rarityName = LanguageManager.GetLangBySpecificKey(
                "FunSro.Lure",
                "MonsterType" + rarityKey,
                rule.Rarity.ToString()
            );

            return FunSro.Core.Components.LanguageManager.Text("Legacy.LoopConditionValidator.305dc08860", "[Lure] Paused: {0} = {1}, threshold ≥ {2} within 15m of center.", rarityName, count, rule.Count);
        }

        if (!_monsterPaused)
            return null;

        if (_belowThresholdSince == null)
            _belowThresholdSince = Environment.TickCount64;

        if (Environment.TickCount64 - _belowThresholdSince.Value < ResumeStabilityDelayMs)
            return FunSro.Core.Components.LanguageManager.Text("Legacy.LoopConditionValidator.6fc6d43e5f", "[Lure] Monster count fell; waiting 2 seconds before resuming.");

        Reset();
        return null;
    }
}
