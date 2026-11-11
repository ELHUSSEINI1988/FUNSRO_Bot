using FunSro.Core;

namespace FunSro.Training.Bundle.Protection;

internal class ManaRecovery
{
    public static bool Active => PlayerConfig.Get<bool>("FunSro.Protection.checkUseSkillMP");
    public static int Value => PlayerConfig.Get("FunSro.Protection.numPlayerSkillMPMin", 50);
    public static uint SkillId => PlayerConfig.Get<uint>("FunSro.Protection.MpSkill");
    public static double Current => 100.0 * Game.Player.Mana / Game.Player.MaximumMana;
}
