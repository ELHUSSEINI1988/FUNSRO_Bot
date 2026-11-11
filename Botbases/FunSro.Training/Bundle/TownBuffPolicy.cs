using System;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Objects.Skill;

namespace FunSro.Training.Bundle;

/// <summary>
///     Decides which buff skills may be used while the player is inside a town.
///     When <c>Cast all buffs in towns</c> is disabled, only movement-speed buffs are allowed.
/// </summary>
internal static class TownBuffPolicy
{
    /// <summary>
    ///     Skill parameter used by movement-speed effects (speed drug, Gyeonggong, MSPEED buffs, ...).
    /// </summary>
    private const int MovementSpeedParam = 1752396901;

    private static readonly string[] MovementSpeedCodeMarkers =
    {
        "MSPEED",
        "MOVE_SPEED",
        "GYEONGGONG",
    };

    /// <summary>
    ///     Gets a value indicating whether every buff is allowed in town (legacy behavior).
    /// </summary>
    public static bool CastAllBuffsInTowns =>
        PlayerConfig.Get<bool>("FunSro.Skills.checkCastBuffsInTowns", false);

    /// <summary>
    ///     Gets a value indicating whether the player is currently inside a town region.
    /// </summary>
    public static bool IsInTown()
    {
        return Game.Ready
            && Game.Player != null
            && RegionInfoManager.IsTownRegion(Game.Player.Movement.Source.Region);
    }

    /// <summary>
    ///     Determines whether the specified buff may be cast while in town.
    /// </summary>
    /// <param name="skill">The buff skill.</param>
    /// <param name="castAllBuffsInTowns">Whether the legacy all-buffs mode is enabled.</param>
    public static bool IsAllowedInTown(SkillInfo skill, bool castAllBuffsInTowns)
    {
        return castAllBuffsInTowns || IsMovementSpeedBuff(skill);
    }

    /// <summary>
    ///     Determines whether the skill is a movement-speed buff (not an attack-speed or other buff).
    /// </summary>
    public static bool IsMovementSpeedBuff(SkillInfo skill)
    {
        var record = skill?.Record;
        if (record == null)
            return false;

        if (record.Params != null && record.Params.Contains(MovementSpeedParam))
            return true;

        var code = record.Basic_Code;
        if (string.IsNullOrEmpty(code))
            return false;

        foreach (var marker in MovementSpeedCodeMarkers)
        {
            if (code.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }
}
