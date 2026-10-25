using TNBot.Core;
using TNBot.Core.Objects;

namespace TNBot.Training.Bundle.Protection;

internal class BadStateRecovery
{
    public static bool Active => PlayerConfig.Get<bool>("TNBot.Protection.checkUseBadStatusSkill");
    public static uint SkillId => PlayerConfig.Get<uint>("TNBot.Protection.BadStatusSkill");
    public static uint SkillIdForUniversall => PlayerConfig.Get<uint>("TNBot.Protection.BadStatusSkill");
    public static uint SkillIdForPurification => PlayerConfig.Get<uint>("TNBot.Protection.BadStatusSkill");
    public static bool IsInBadStatus => IsUniversall || IsPurification;

    public static bool IsUniversall => (Game.Player.BadEffect & BadEffectAll.UniversallPillEffects) != 0;
    public static bool IsPurification => (Game.Player.BadEffect & BadEffectAll.PurificationPillEffects) != 0;
}
