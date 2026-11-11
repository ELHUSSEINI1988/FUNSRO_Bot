using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Skill;

namespace FunSro.Skills.Subscriber;

internal static class LoadCharacterSubscriber
{
    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", LoadSkillSettings);
    }

    private static void LoadSkillSettings()
    {
        Game.Player.TryGetAbilitySkills(out var abilitySkills);

        var skills = SkillManager.Skills;
        foreach (var rarity in skills.Keys.ToList())
            skills[rarity] = new List<SkillInfo>();

        var buffs = new List<SkillInfo>();

        foreach (var buffId in PlayerConfig.GetArray<uint>("FunSro.Skills.Buffs"))
        {
            var skillInfo = Game.Player.Skills.GetSkillInfoById(buffId);
            if (skillInfo == null)
            {
                skillInfo = abilitySkills.FirstOrDefault(p => p.Id == buffId);
                if (skillInfo == null)
                    continue;
            }

            buffs.Add(skillInfo);
        }

        for (var i = 0; i < 9; i++)
        {
            var skillIds = PlayerConfig.GetArray<uint>("FunSro.Skills.Attacks_" + i);

            foreach (var skillId in skillIds)
            {
                var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
                if (skillInfo == null)
                    continue;

                switch (i)
                {
                    case 1:
                        skills[MonsterRarity.Champion].Add(skillInfo);
                        continue;
                    case 2:
                        skills[MonsterRarity.Giant].Add(skillInfo);
                        continue;
                    case 3:
                        skills[MonsterRarity.GeneralParty].Add(skillInfo);
                        continue;
                    case 4:
                        skills[MonsterRarity.ChampionParty].Add(skillInfo);
                        continue;
                    case 5:
                        skills[MonsterRarity.GiantParty].Add(skillInfo);
                        continue;
                    case 6:
                        skills[MonsterRarity.Elite].Add(skillInfo);
                        continue;
                    case 7:
                        skills[MonsterRarity.EliteStrong].Add(skillInfo);
                        continue;
                    case 8:
                        skills[MonsterRarity.Unique].Add(skillInfo);
                        continue;
                    default:
                        skills[MonsterRarity.General].Add(skillInfo);
                        continue;
                }
            }
        }

        var imbueSkillId = PlayerConfig.Get<uint>("FunSro.Skills.Imbue");
        var teleportSkillId = PlayerConfig.Get<uint>("FunSro.Skills.TeleportSkill");

        var resurrectionSkillIds = PlayerConfig.GetArray<uint>("FunSro.Skills.ResurrectionSkills").ToList();
        if (resurrectionSkillIds.Count == 0)
        {
            var legacyResurrectionSkillId = PlayerConfig.Get<uint>("FunSro.Skills.ResurrectionSkill");
            if (legacyResurrectionSkillId != 0)
                resurrectionSkillIds.Add(legacyResurrectionSkillId);
        }

        var resurrectionSkills = resurrectionSkillIds
            .Select(Game.Player.Skills.GetSkillInfoById)
            .Where(skill => skill != null)
            .ToList();

        SkillManager.Skills = skills;
        SkillManager.Buffs = buffs;
        SkillManager.ImbueSkill = imbueSkillId == 0 ? null : Game.Player.Skills.GetSkillInfoById(imbueSkillId);
        SkillManager.TeleportSkill = teleportSkillId == 0 ? null : Game.Player.Skills.GetSkillInfoById(teleportSkillId);
        SkillManager.ResurrectionSkills = resurrectionSkills;
        SkillManager.ResurrectionSkill = resurrectionSkills.FirstOrDefault();
    }
}
