using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Components.Command;

namespace FunSro.CommandCenter.Components.Command;

internal class StartHereCommandExecutor : ICommandExecutor
{
    public string CommandName => "here";

    public string CommandDescription => "Set training area and start bot";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification("[FunSro] Starting bot at the current location");

        return CommandManager.Execute("area", true) && CommandManager.Execute("start", true);
    }
}
