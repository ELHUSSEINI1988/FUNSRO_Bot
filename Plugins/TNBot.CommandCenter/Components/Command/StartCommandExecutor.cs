using TNBot.Core;
using TNBot.Core.Components.Command;

namespace TNBot.CommandCenter.Components.Command;

internal class StartCommandExecutor : ICommandExecutor
{
    public string CommandName => "start";

    public string CommandDescription => "Start the bot";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification($"[TNBot] Starting bot [{Kernel.Bot?.Botbase.Title}]");

        Kernel.Bot?.Start();

        return Kernel.Bot?.Running == true;
    }
}
