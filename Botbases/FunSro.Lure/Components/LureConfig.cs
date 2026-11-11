using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Objects;

namespace FunSro.Lure.Components;

internal static class LureConfig
{
    /// <summary>
    ///     Gets or sets the list of monster stop rules. Persisted as <c>rarity:count:enabled</c> entries
    ///     separated by semicolons.
    /// </summary>
    public static List<MonsterStopRule> MonsterStopRules
    {
        get
        {
            var raw = PlayerConfig.Get<string>("FunSro.Lure.MonsterStopRules", null);
            if (raw == null)
            {
                return new List<MonsterStopRule>
                {
                    new()
                    {
                        Rarity = SelectedMonsterType,
                        Count = Math.Max(1, NumMonsterType),
                    },
                };
            }

            var rules = new List<MonsterStopRule>();

            foreach (var entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split(':');
                if (
                    parts.Length != 3
                    || !byte.TryParse(parts[0], out var rarityValue)
                    || !Enum.IsDefined(typeof(MonsterRarity), rarityValue)
                )
                    continue;

                var rarity = (MonsterRarity)rarityValue;

                // The legacy UI only supports real monster rarities, not the party/elite pseudo types.
                if (rarity is MonsterRarity.Elite or MonsterRarity.EliteStrong or MonsterRarity.Event)
                    continue;

                if (!int.TryParse(parts[1], out var count) || count < 1 || count > 999)
                    continue;

                if (parts[2] != "0" && parts[2] != "1")
                    continue;

                rules.Add(
                    new MonsterStopRule
                    {
                        Rarity = rarity,
                        Count = count,
                        Enabled = parts[2] == "1",
                    }
                );
            }

            return rules;
        }
        set =>
            PlayerConfig.Set(
                "FunSro.Lure.MonsterStopRules",
                string.Join(";", value.Select(rule => $"{(byte)rule.Rarity}:{rule.Count}:{(rule.Enabled ? 1 : 0)}"))
            );
    }

    public static bool UseSpeedDrug
    {
        get => PlayerConfig.Get("FunSro.Training.checkUseSpeedDrug", true);
        set => PlayerConfig.Set("FunSro.Training.checkUseSpeedDrug", value);
    }

    public static bool UseHowlingShout
    {
        get => PlayerConfig.Get("FunSro.Lure.UseHowlingShout", false) && Game.Player.Race == ObjectCountry.Europe;
        set => PlayerConfig.Set("FunSro.Lure.UseHowlingShout", value);
    }

    public static bool UseNormalAttack
    {
        get => PlayerConfig.Get("FunSro.Lure.UseNormalAttack", false);
        set => PlayerConfig.Set("FunSro.Lure.UseNormalAttack", value);
    }

    public static bool StopIfNumPartyMemberDead
    {
        get => PlayerConfig.Get("FunSro.Lure.StopIfNumPartyMemberDead", false);
        set => PlayerConfig.Set("FunSro.Lure.StopIfNumPartyMemberDead", value);
    }

    public static int NumPartyMemberDead
    {
        get => PlayerConfig.Get("FunSro.Lure.NumPartyMemberDead", 3);
        set => PlayerConfig.Set("FunSro.Lure.NumPartyMemberDead", value);
    }

    public static bool StopIfNumPartyMember
    {
        get => PlayerConfig.Get("FunSro.Lure.StopIfNumPartyMember", false);
        set => PlayerConfig.Set("FunSro.Lure.StopIfNumPartyMember", value);
    }

    public static int NumPartyMember
    {
        get => PlayerConfig.Get("FunSro.Lure.NumPartyMember", 3);
        set => PlayerConfig.Set("FunSro.Lure.NumPartyMember", value);
    }

    public static bool StopIfNumMonsterType
    {
        get => PlayerConfig.Get("FunSro.Lure.StopIfNumMonsterType", false);
        set => PlayerConfig.Set("FunSro.Lure.StopIfNumMonsterType", value);
    }

    public static MonsterRarity SelectedMonsterType
    {
        get
        {
            var rarity = PlayerConfig.GetEnum("FunSro.Lure.SelectedMonsterType", MonsterRarity.General);

            // The single-selection UI cannot meaningfully target these pseudo rarities.
            return rarity is MonsterRarity.Elite or MonsterRarity.EliteStrong or MonsterRarity.Event
                ? MonsterRarity.General
                : rarity;
        }
        set => PlayerConfig.Set("FunSro.Lure.SelectedMonsterType", (byte)value);
    }

    public static int NumMonsterType
    {
        get => PlayerConfig.Get("FunSro.Lure.NumMonsterType", 3);
        set => PlayerConfig.Set("FunSro.Lure.NumMonsterType", value);
    }

    public static bool StopIfNumPartyMembersOnSpot
    {
        get => PlayerConfig.Get("FunSro.Lure.StopIfNumPartyMembersOnSpot", false);
        set => PlayerConfig.Set("FunSro.Lure.StopIfNumPartyMembersOnSpot", value);
    }

    public static int NumPartyMembersOnSpot
    {
        get => PlayerConfig.Get("FunSro.Lure.NumPartyMembersOnSpot", 3);
        set => PlayerConfig.Set("FunSro.Lure.NumPartyMembersOnSpot", value);
    }

    public static bool UseScript
    {
        get => PlayerConfig.Get("FunSro.Lure.UseScript", false);
        set => PlayerConfig.Set("FunSro.Lure.UseScript", value);
    }

    public static string SelectedScriptPath
    {
        get => PlayerConfig.Get("FunSro.Lure.SelectedScriptPath", "");
        set => PlayerConfig.Set("FunSro.Lure.SelectedScriptPath", value);
    }

    public static bool WalkRandomly
    {
        get => PlayerConfig.Get("FunSro.Lure.WalkRandomly", true);
        set => PlayerConfig.Set("FunSro.Lure.WalkRandomly", value);
    }

    public static bool StayAtCenter
    {
        get => PlayerConfig.Get("FunSro.Lure.StayAtCenter", false);
        set => PlayerConfig.Set("FunSro.Lure.StayAtCenter", value);
    }

    public static bool StayAtCenterFor
    {
        get => PlayerConfig.Get("FunSro.Lure.StayAtCenterFor", false);
        set => PlayerConfig.Set("FunSro.Lure.StayAtCenterFor", value);
    }

    public static int StayAtCenterForSeconds
    {
        get => PlayerConfig.Get("FunSro.Lure.StayAtCenterForSeconds", 5);
        set => PlayerConfig.Set("FunSro.Lure.StayAtCenterForSeconds", value);
    }

    public static bool NoHowlingAtCenter
    {
        get => PlayerConfig.Get("FunSro.Lure.NoHowlingAtCenter", true);
        set => PlayerConfig.Set("FunSro.Lure.NoHowlingAtCenter", value);
    }

    public static bool UseAttackingSkills
    {
        get => PlayerConfig.Get("FunSro.Lure.UseAttackingSkills", false);
        set => PlayerConfig.Set("FunSro.Lure.UseAttackingSkills", value);
    }

    public static string WalkscriptPath
    {
        get => PlayerConfig.Get("FunSro.Walkback.File", "");
        set => PlayerConfig.Set("FunSro.Walkback.File", value);
    }

    public static Area Area
    {
        get
        {
            var region = PlayerConfig.Get<ushort>("FunSro.Lure.Area.Region");
            var x = PlayerConfig.Get("FunSro.Lure.Area.X", 0f);
            var y = PlayerConfig.Get("FunSro.Lure.Area.Y", 0f);
            var z = PlayerConfig.Get("FunSro.Lure.Area.Z", 0f);
            var r = PlayerConfig.Get("FunSro.Lure.Area.Radius", 50);

            return new Area
            {
                Name = "Lure",
                Position = new Position(region, x, y, z),
                Radius = r,
            };
        }
        set
        {
            PlayerConfig.Set("FunSro.Lure.Area.Region", value.Position.Region);
            PlayerConfig.Set("FunSro.Lure.Area.X", value.Position.XOffset);
            PlayerConfig.Set("FunSro.Lure.Area.Y", value.Position.YOffset);
            PlayerConfig.Set("FunSro.Lure.Area.Z", value.Position.ZOffset);
            PlayerConfig.Set("FunSro.Lure.Area.Radius", value.Radius);
        }
    }
}
