using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Components.Command;

namespace TNBot.CommandCenter.Components.Command;

internal class StartHereCommandExecutor : ICommandExecutor
{
    public string CommandName => "here";

    public string CommandDescription => "Set training area and start bot";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification("[TNBot] Starting bot at the current location");

        return CommandManager.Execute("area", true) && CommandManager.Execute("start", true);
    }
}
