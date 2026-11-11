using FunSro.Core;
using FunSro.Core.Components.Command;
using FunSro.Core.Event;

namespace FunSro.CommandCenter.Components.Command;

internal class ShowBotCommandExecutor : ICommandExecutor
{
    public string CommandName => "show";

    public string CommandDescription => "Show the bot window";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification("[FunSro] Showing bot window");

        EventManager.FireEvent("OnShowBotWindow");

        return true;
    }
}
