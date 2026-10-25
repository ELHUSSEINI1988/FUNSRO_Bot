using TNBot.Core;

namespace TNBot.Training.Bundle.Protection;

internal class HealthRecovery
{
    public static bool Active => PlayerConfig.Get<bool>("TNBot.Protection.checkUseSkillHP");
    public static int Value => PlayerConfig.Get("TNBot.Protection.numPlayerSkillHPMin", 50);
    public static uint SkillId => PlayerConfig.Get<uint>("TNBot.Protection.HpSkill");
    public static double Current => 100.0 * Game.Player.Health / Game.Player.MaximumHealth;
}
