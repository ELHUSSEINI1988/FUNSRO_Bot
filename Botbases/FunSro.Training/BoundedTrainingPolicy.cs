using System.Collections.Generic;
using System;
using FunSro.Core.Objects;

namespace FunSro.Training;

// A stop/evidence policy around the existing bundles; never selects, casts or sends packets.
public sealed class BoundedTrainingPolicy
{
    public static bool AllowsMonster(string code, int level, MonsterRarity rarity) =>
        string.Equals(code, "MOB_CH_MANGNYANG", StringComparison.Ordinal)
        && level >= 1 && level <= 5 && (rarity == MonsterRarity.General || rarity == MonsterRarity.Champion);
    private readonly HashSet<uint> _deaths = new();
    public long StartedMs { get; }
    public int ConfirmedAttacks { get; private set; }
    public int ConfirmedKills => _deaths.Count;
    public bool AdvancedStage => ConfirmedKills > 0;
    public bool Cancelled { get; private set; }
    private readonly bool _requireCombatProof;
    public BoundedTrainingPolicy(long startedMs) : this(startedMs, true) { }
    public BoundedTrainingPolicy(long startedMs, bool requireCombatProof)
    { StartedMs = startedMs; _requireCombatProof = requireCombatProof; }
    public void Cancel() => Cancelled = true;
    public void Record(uint skillId, uint targetId, int damage, bool dead, bool allowedMonster)
    {
        if (Cancelled || !allowedMonster || skillId != 952 || damage <= 0 || targetId == 0) return;
        ConfirmedAttacks++;
        if (dead) _deaths.Add(targetId);
    }
    public string StopReason(long nowMs, bool identityValid, bool ready, int hpPercent, int mp)
    {
        if (Cancelled) return "Cancelled";
        if (!identityValid) return "IdentityLost";
        if (!ready) return "WorldNotReady";
        if (hpPercent < 70) return "HpBelow70Percent";
        if (mp < 68) return "InsufficientAttackMP";
        if (ConfirmedKills >= 3) return "ThreeConfirmedKills";
        if (nowMs - StartedMs >= 45000) return "45SecondDeadline";
        if (_requireCombatProof && !AdvancedStage && nowMs - StartedMs >= 15000) return "FirstCombatNotProvenWithin15Seconds";
        return null;
    }
}
