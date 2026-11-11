using FunSro.Core;

namespace FunSro.Training.Bundle.Protection;

internal class HealthRecovery
{
    public static bool Active => PlayerConfig.Get<bool>("FunSro.Protection.checkUseSkillHP");
    public static int Value => PlayerConfig.Get("FunSro.Protection.numPlayerSkillHPMin", 50);
    public static uint SkillId => PlayerConfig.Get<uint>("FunSro.Protection.HpSkill");
    public static double Current => 100.0 * Game.Player.Health / Game.Player.MaximumHealth;
}
