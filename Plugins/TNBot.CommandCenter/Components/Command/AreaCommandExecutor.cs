using TNBot.Core;
using TNBot.Core.Components.Command;
using TNBot.Core.Event;

namespace TNBot.CommandCenter.Components.Command;

internal class AreaCommandExecutor : ICommandExecutor
{
    public string CommandName => "area";

    public string CommandDescription => "Set the training area";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification(
                $"[TNBot] Setting training area to X={Game.Player.Position.X:0.00} Y={Game.Player.Position.Y:0.00} R=50"
            );

        PlayerConfig.Set("TNBot.Area.Region", Game.Player.Position.Region);
        PlayerConfig.Set("TNBot.Area.X", Game.Player.Position.XOffset.ToString("0.0"));
        PlayerConfig.Set("TNBot.Area.Y", Game.Player.Position.YOffset.ToString("0.0"));
        PlayerConfig.Set("TNBot.Area.Z", Game.Player.Position.ZOffset.ToString("0.0"));
        PlayerConfig.Get("TNBot.Area.Radius", 50);

        EventManager.FireEvent("OnSetTrainingArea");

        return true;
    }
}
