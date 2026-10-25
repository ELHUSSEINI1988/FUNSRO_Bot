using System;
using System.Collections.Generic;
using System.Linq;
using TNBot.Core;
using TNBot.Core.Client.ReferenceObjects;
using TNBot.Core.Objects;

namespace TNBot.Lure.Components;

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
            var raw = PlayerConfig.Get<string>("TNBot.Lure.MonsterStopRules", null);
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
                "TNBot.Lure.MonsterStopRules",
                string.Join(";", value.Select(rule => $"{(byte)rule.Rarity}:{rule.Count}:{(rule.Enabled ? 1 : 0)}"))
            );
    }

    public static bool UseSpeedDrug
    {
        get => PlayerConfig.Get("TNBot.Training.checkUseSpeedDrug", true);
        set => PlayerConfig.Set("TNBot.Training.checkUseSpeedDrug", value);
    }

    public static bool UseHowlingShout
    {
        get => PlayerConfig.Get("TNBot.Lure.UseHowlingShout", false) && Game.Player.Race == ObjectCountry.Europe;
        set => PlayerConfig.Set("TNBot.Lure.UseHowlingShout", value);
    }

    public static bool UseNormalAttack
    {
        get => PlayerConfig.Get("TNBot.Lure.UseNormalAttack", false);
        set => PlayerConfig.Set("TNBot.Lure.UseNormalAttack", value);
    }

    public static bool StopIfNumPartyMemberDead
    {
        get => PlayerConfig.Get("TNBot.Lure.StopIfNumPartyMemberDead", false);
        set => PlayerConfig.Set("TNBot.Lure.StopIfNumPartyMemberDead", value);
    }

    public static int NumPartyMemberDead
    {
        get => PlayerConfig.Get("TNBot.Lure.NumPartyMemberDead", 3);
        set => PlayerConfig.Set("TNBot.Lure.NumPartyMemberDead", value);
    }

    public static bool StopIfNumPartyMember
    {
        get => PlayerConfig.Get("TNBot.Lure.StopIfNumPartyMember", false);
        set => PlayerConfig.Set("TNBot.Lure.StopIfNumPartyMember", value);
    }

    public static int NumPartyMember
    {
        get => PlayerConfig.Get("TNBot.Lure.NumPartyMember", 3);
        set => PlayerConfig.Set("TNBot.Lure.NumPartyMember", value);
    }

    public static bool StopIfNumMonsterType
    {
        get => PlayerConfig.Get("TNBot.Lure.StopIfNumMonsterType", false);
        set => PlayerConfig.Set("TNBot.Lure.StopIfNumMonsterType", value);
    }

    public static MonsterRarity SelectedMonsterType
    {
        get
        {
            var rarity = PlayerConfig.GetEnum("TNBot.Lure.SelectedMonsterType", MonsterRarity.General);

            // The single-selection UI cannot meaningfully target these pseudo rarities.
            return rarity is MonsterRarity.Elite or MonsterRarity.EliteStrong or MonsterRarity.Event
                ? MonsterRarity.General
                : rarity;
        }
        set => PlayerConfig.Set("TNBot.Lure.SelectedMonsterType", (byte)value);
    }

    public static int NumMonsterType
    {
        get => PlayerConfig.Get("TNBot.Lure.NumMonsterType", 3);
        set => PlayerConfig.Set("TNBot.Lure.NumMonsterType", value);
    }

    public static bool StopIfNumPartyMembersOnSpot
    {
        get => PlayerConfig.Get("TNBot.Lure.StopIfNumPartyMembersOnSpot", false);
        set => PlayerConfig.Set("TNBot.Lure.StopIfNumPartyMembersOnSpot", value);
    }

    public static int NumPartyMembersOnSpot
    {
        get => PlayerConfig.Get("TNBot.Lure.NumPartyMembersOnSpot", 3);
        set => PlayerConfig.Set("TNBot.Lure.NumPartyMembersOnSpot", value);
    }

    public static bool UseScript
    {
        get => PlayerConfig.Get("TNBot.Lure.UseScript", false);
        set => PlayerConfig.Set("TNBot.Lure.UseScript", value);
    }

    public static string SelectedScriptPath
    {
        get => PlayerConfig.Get("TNBot.Lure.SelectedScriptPath", "");
        set => PlayerConfig.Set("TNBot.Lure.SelectedScriptPath", value);
    }

    public static bool WalkRandomly
    {
        get => PlayerConfig.Get("TNBot.Lure.WalkRandomly", true);
        set => PlayerConfig.Set("TNBot.Lure.WalkRandomly", value);
    }

    public static bool StayAtCenter
    {
        get => PlayerConfig.Get("TNBot.Lure.StayAtCenter", false);
        set => PlayerConfig.Set("TNBot.Lure.StayAtCenter", value);
    }

    public static bool StayAtCenterFor
    {
        get => PlayerConfig.Get("TNBot.Lure.StayAtCenterFor", false);
        set => PlayerConfig.Set("TNBot.Lure.StayAtCenterFor", value);
    }

    public static int StayAtCenterForSeconds
    {
        get => PlayerConfig.Get("TNBot.Lure.StayAtCenterForSeconds", 5);
        set => PlayerConfig.Set("TNBot.Lure.StayAtCenterForSeconds", value);
    }

    public static bool NoHowlingAtCenter
    {
        get => PlayerConfig.Get("TNBot.Lure.NoHowlingAtCenter", true);
        set => PlayerConfig.Set("TNBot.Lure.NoHowlingAtCenter", value);
    }

    public static bool UseAttackingSkills
    {
        get => PlayerConfig.Get("TNBot.Lure.UseAttackingSkills", false);
        set => PlayerConfig.Set("TNBot.Lure.UseAttackingSkills", value);
    }

    public static string WalkscriptPath
    {
        get => PlayerConfig.Get("TNBot.Walkback.File", "");
        set => PlayerConfig.Set("TNBot.Walkback.File", value);
    }

    public static Area Area
    {
        get
        {
            var region = PlayerConfig.Get<ushort>("TNBot.Lure.Area.Region");
            var x = PlayerConfig.Get("TNBot.Lure.Area.X", 0f);
            var y = PlayerConfig.Get("TNBot.Lure.Area.Y", 0f);
            var z = PlayerConfig.Get("TNBot.Lure.Area.Z", 0f);
            var r = PlayerConfig.Get("TNBot.Lure.Area.Radius", 50);

            return new Area
            {
                Name = "Lure",
                Position = new Position(region, x, y, z),
                Radius = r,
            };
        }
        set
        {
            PlayerConfig.Set("TNBot.Lure.Area.Region", value.Position.Region);
            PlayerConfig.Set("TNBot.Lure.Area.X", value.Position.XOffset);
            PlayerConfig.Set("TNBot.Lure.Area.Y", value.Position.YOffset);
            PlayerConfig.Set("TNBot.Lure.Area.Z", value.Position.ZOffset);
            PlayerConfig.Set("TNBot.Lure.Area.Radius", value.Radius);
        }
    }
}
