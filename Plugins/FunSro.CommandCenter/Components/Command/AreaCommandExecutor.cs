using FunSro.Core;
using FunSro.Core.Components.Command;
using FunSro.Core.Event;

namespace FunSro.CommandCenter.Components.Command;

internal class AreaCommandExecutor : ICommandExecutor
{
    public string CommandName => "area";

    public string CommandDescription => "Set the training area";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification(
                $"[FunSro] Setting training area to X={Game.Player.Position.X:0.00} Y={Game.Player.Position.Y:0.00} R=50"
            );

        PlayerConfig.Set("FunSro.Area.Region", Game.Player.Position.Region);
        PlayerConfig.Set("FunSro.Area.X", Game.Player.Position.XOffset.ToString("0.0"));
        PlayerConfig.Set("FunSro.Area.Y", Game.Player.Position.YOffset.ToString("0.0"));
        PlayerConfig.Set("FunSro.Area.Z", Game.Player.Position.ZOffset.ToString("0.0"));
        PlayerConfig.Get("FunSro.Area.Radius", 50);

        EventManager.FireEvent("OnSetTrainingArea");

        return true;
    }
}
