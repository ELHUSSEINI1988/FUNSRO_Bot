using TNBot.Core;

namespace TNBot.Training.Bundle.Protection;

internal class ManaRecovery
{
    public static bool Active => PlayerConfig.Get<bool>("TNBot.Protection.checkUseSkillMP");
    public static int Value => PlayerConfig.Get("TNBot.Protection.numPlayerSkillMPMin", 50);
    public static uint SkillId => PlayerConfig.Get<uint>("TNBot.Protection.MpSkill");
    public static double Current => 100.0 * Game.Player.Mana / Game.Player.MaximumMana;
}
