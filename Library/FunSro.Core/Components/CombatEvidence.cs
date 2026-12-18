using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core.Event;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Components;

// Session-local correlation only. Never sends packets or changes the combat engine.
public sealed class CombatEvidenceLedger
{
    private readonly Dictionary<uint, (uint skill, uint target, long time)> _actions = new();
    private readonly Dictionary<uint, long> _damaged = new();
    private readonly Dictionary<uint, long> _dead = new();
    private readonly HashSet<uint> _reported = new(), _credited = new();
    public void Reset() { _actions.Clear(); _damaged.Clear(); _dead.Clear(); _reported.Clear(); _credited.Clear(); }
    public void Spawn(uint target)
    {
        _damaged.Remove(target); _dead.Remove(target); _reported.Remove(target); _credited.Remove(target);
        foreach (var id in _actions.Where(p => p.Value.target == target).Select(p => p.Key).ToArray()) _actions.Remove(id);
    }
    public void Accept(uint action, uint skill, uint target, long now)
    {
        if (action == 0 || skill == 0 || target == 0) return;
        if (_dead.Count >= 8192 || _damaged.Count >= 8192) Reset();
        foreach (var id in _actions.Where(p => now - p.Value.time > 120000).Select(p => p.Key).ToArray()) _actions.Remove(id);
        if (_actions.Count >= 2048) _actions.Remove(_actions.First().Key);
        _actions[action] = (skill, target, now);
    }
    public uint Resolve(uint action, uint target, long now) =>
        _actions.TryGetValue(action, out var a) && a.target == target && now >= a.time && now - a.time <= 120000 ? a.skill : 0;
    public (bool defeated, bool credited) Hit(uint action, uint target, int damage, bool fatal, long now)
    {
        if (damage <= 0 || Resolve(action, target, now) == 0) return (false, false);
        _damaged[target] = now;
        if (fatal) _dead[target] = now;
        return Report(target, fatal, now);
    }
    public (bool defeated, bool credited) Death(uint target, long now)
    {
        if (_dead.Count >= 8192 && !_dead.ContainsKey(target)) return (false, false);
        _dead[target] = now;
        return Report(target, false, now);
    }
    private (bool defeated, bool credited) Report(uint target, bool fatal, long now)
    {
        if (!_dead.TryGetValue(target, out var death) || now < death || now - death > 120000 || !_damaged.TryGetValue(target, out var hit) || now < hit || now - hit > 120000)
            return (false, false);
        return (_reported.Add(target), fatal && _credited.Add(target));
    }
}

public static class CombatEvidence
{
    private static readonly object Sync = new();
    private static readonly CombatEvidenceLedger Ledger = new();
    public static void Reset() { lock (Sync) Ledger.Reset(); }
    public static void Spawn(uint uid) { lock (Sync) Ledger.Spawn(uid); }
    public static void Accept(Objects.Action action)
    {
        if (Game.Player == null || Game.Player.UniqueId == 0 || action.ExecutorId != Game.Player.UniqueId || !IsMonster(action.TargetId)) return;
        lock (Sync) Ledger.Accept(action.Id, action.SkillId, action.TargetId, Environment.TickCount64);
    }
    private static bool IsMonster(uint uid) => SpawnManager.TryGetEntity<SpawnedMonster>(uid, out var m) && m.IsMob;
    public static void Hit(Objects.Action action, uint target, int damage, bool fatal)
    {
        if (!IsMonster(target)) return;
        lock (Sync)
        {
            long now = Environment.TickCount64;
            uint skill = Ledger.Resolve(action.Id, target, now);
            if (skill == 0) return;
            var result = Ledger.Hit(action.Id, target, damage, fatal, now);
            Log.Notify($"[Combat] DAMAGE action={action.Id} skill={skill} target={target} dmg={damage} fatal={fatal} defeated={result.defeated} credited={result.credited}");
            EventManager.FireEvent("OnTrainingCombatEvidence", action.Id, skill, target, damage, fatal, now);
            Publish(target, result);
        }
    }
    public static void Death(uint target)
    {
        if (!IsMonster(target)) return;
        lock (Sync)
        {
            var result = Ledger.Death(target, Environment.TickCount64);
            Log.Notify($"[Combat] DEATH target={target} defeated={result.defeated} credited={result.credited}");
            Publish(target, result);
        }
    }
    private static void Publish(uint target, (bool defeated, bool credited) result)
    {
        if (result.defeated) EventManager.FireEvent("OnTargetDefeated", target);
        if (result.credited)
        {
            EventManager.FireEvent("OnPlayerKillCredited", target);
            EventManager.FireEvent("OnKillEnemy"); // Legacy event now requires an attributed fatal hit.
        }
    }
}
