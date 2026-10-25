using TNBot.Core;
using TNBot.Core.Components.Command;
using TNBot.Core.Event;

namespace TNBot.CommandCenter.Components.Command;

internal class ShowBotCommandExecutor : ICommandExecutor
{
    public string CommandName => "show";

    public string CommandDescription => "Show the bot window";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification("[TNBot] Showing bot window");

        EventManager.FireEvent("OnShowBotWindow");

        return true;
    }
}
