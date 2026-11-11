using FunSro.Core;
using FunSro.Core.Components.Command;

namespace FunSro.CommandCenter.Components.Command;

internal class StopCommandExecutor : ICommandExecutor
{
    public string CommandName => "stop";

    public string CommandDescription => "Stop the bot";

    public bool Execute(bool silent)
    {
        if (!silent)
            Game.ShowNotification($"[FunSro] Stopping bot [{Kernel.Bot?.Botbase.Title}]");

        Kernel.Bot?.Stop();

        return Kernel.Bot?.Running == false;
    }
}
