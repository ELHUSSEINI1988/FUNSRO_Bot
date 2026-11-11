using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Party;
using FunSro.Core.Objects.Skill;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Training.Bundle.Resurrect;

internal class ResurrectBundle : IBundle
{
    private const int ResurrectRetryDelay = 5000;
    private const double MaxResurrectDistance = 100;

    private SpawnedPlayer _pendingTarget;
    private int _requestTick;

    /// <summary>
    ///     The last resurrected players and the tick of the attempt (case-insensitive names).
    /// </summary>
    public Dictionary<string, int> _lastResurrectedPlayers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Gets a value indicating whether a resurrection request is currently awaiting its response.
    /// </summary>
    public bool ResurrectionPending { get; private set; }

    public void Invoke()
    {
        ResurrectionPending = false;

        if (
            !Kernel.Bot.Running
            || !Game.Ready
            || Game.Player == null
            || Game.Player.State.LifeState == LifeState.Dead
            || Game.Player.HasActiveVehicle
            || Game.Player.Teleportation != null
        )
        {
            _pendingTarget = null;
            return;
        }

        var resurrectParty = PlayerConfig.Get<bool>("FunSro.Skills.checkResurrectParty", false);
        var resurrectOutsideParty = PlayerConfig.Get<bool>("FunSro.Skills.checkResurrectOutsideParty", false);

        if (!resurrectParty && !resurrectOutsideParty)
        {
            _pendingTarget = null;
            return;
        }

        // Wait for the server response of the last request before trying again.
        if (_pendingTarget != null)
        {
            if (_pendingTarget.State.LifeState == LifeState.Dead && Kernel.TickCount - _requestTick < ResurrectRetryDelay)
            {
                ResurrectionPending = true;
                return;
            }

            _pendingTarget = null;
        }

        if (!Game.Player.CanAttack)
            return;

        var skills = GetResurrectionSkills();
        if (skills.Count == 0)
            return;

        if (resurrectParty)
        {
            var party = Game.Party;
            if (party?.Members != null)
            {
                foreach (var member in party.Members)
                {
                    if (TryResurrect(member.Name, member.Player, skills))
                        return;
                }
            }
        }

        if (!resurrectOutsideParty)
            return;

        var configuredPlayers = new HashSet<string>(
            PlayerConfig
                .GetArray<string>("FunSro.Skills.ResurrectionOutsidePartyPlayers", ',')
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim()),
            StringComparer.OrdinalIgnoreCase
        );

        if (configuredPlayers.Count == 0)
            return;

        var partyPlayerNames = new HashSet<string>(
            Game.Party?.Members?.Select(member => member.Name) ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase
        );

        if (!SpawnManager.TryGetEntities<SpawnedPlayer>(out var spawnedPlayers))
            return;

        // Only skills that can target a dead body work on players outside the party.
        var deadTargetSkills = skills.Where(skill => skill.Record.TargetEtc_SelectDeadBody).ToList();
        if (deadTargetSkills.Count == 0)
            return;

        var candidates = spawnedPlayers
            .Where(player =>
                player != null
                && !string.IsNullOrWhiteSpace(player.Name)
                && configuredPlayers.Contains(player.Name)
                && !partyPlayerNames.Contains(player.Name)
                && player.State.LifeState == LifeState.Dead
            )
            .OrderBy(player => player.Movement.Source.DistanceTo(Game.Player.Movement.Source))
            .ThenBy(player => player.UniqueId);

        foreach (var player in candidates)
        {
            if (TryResurrect(player.Name, player, deadTargetSkills))
                break;
        }
    }

    private static List<SkillInfo> GetResurrectionSkills()
    {
        var skills = SkillManager.ResurrectionSkills;
        if (skills == null || skills.Count == 0)
            skills = new List<SkillInfo> { SkillManager.ResurrectionSkill }.Where(skill => skill != null).ToList();

        return skills;
    }

    private bool TryResurrect(string playerName, SpawnedPlayer player, IEnumerable<SkillInfo> resurrectionSkills)
    {
        if (player == null || player.State.LifeState != LifeState.Dead)
            return false;

        if (
            _lastResurrectedPlayers.TryGetValue(playerName, out var lastAttempt)
            && Kernel.TickCount - lastAttempt < ResurrectRetryDelay
        )
            return false;

        var distance = player.Movement.Source.DistanceTo(Game.Player.Movement.Source);
        if (distance > MaxResurrectDistance)
            return false;

        var skill = resurrectionSkills.FirstOrDefault(candidate =>
            candidate.CanBeCasted
            && (candidate.Record.Action_Range <= 0 || distance <= candidate.Record.Action_Range / 10f + 1f)
        );

        if (skill == null)
            return false;

        ResurrectionPending = true;

        if (Game.Player.InAction)
            return true;

        _lastResurrectedPlayers[playerName] = Kernel.TickCount;
        _pendingTarget = player;
        _requestTick = Kernel.TickCount;

        Log.Status($"Resurrecting player {playerName}");
        SkillManager.CastBuff(skill, player.UniqueId, false);

        return true;
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        ResurrectionPending = false;
        _pendingTarget = null;
        _lastResurrectedPlayers.Clear();
    }

    public void Stop()
    {
        ResurrectionPending = false;
        _pendingTarget = null;
        _lastResurrectedPlayers.Clear();
    }
}
