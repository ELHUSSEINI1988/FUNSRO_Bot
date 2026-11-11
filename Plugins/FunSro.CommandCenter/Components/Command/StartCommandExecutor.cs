using FunSro.Core;
using FunSro.Core.Components.Command;

namespace FunSro.CommandCenter.Components.Command;

internal class StartCommandExecutor : ICommandExecutor
{
    public string CommandName => "start";

    public string CommandDescription => "Start the bot";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification($"[FunSro] Starting bot [{Kernel.Bot?.Botbase.Title}]");

        Kernel.Bot?.Start();

        return Kernel.Bot?.Running == true;
    }
}
