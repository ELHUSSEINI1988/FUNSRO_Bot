using System.Collections.Generic;
using System.Threading;

namespace FunSro.Core.Components.Scripting.Commands;

internal class BuyScriptCommand : IScriptCommand
{
    #region Properties

    public string Name => "buy";

    public bool IsBusy { get; private set; }

    public Dictionary<string, string> Arguments => new() { { "Codename", "The code name of the NPC" } };

    #endregion Properties

    #region Methods

    public bool Execute(string[] arguments = null)
    {
        if (arguments == null || arguments.Length < Arguments.Count)
        {
            Log.Warn("[Script] Invalid buy command: NPC code name information missing.");

            return false;
        }

        try
        {
            IsBusy = true;
            Log.Notify("[Script] Purchasing items...");
            if (!ShoppingManager.Enabled) return true; // Disabled shopping is an intentional no-op, not an endless wait.
            if (!ShoppingManager.TrySelectNPC(arguments[0])) return false;

            ShoppingManager.Run(arguments[0]);
            var deadline = System.Environment.TickCount64 + 120000;
            while (!ShoppingManager.Finished && IsBusy && Game.Ready && System.Environment.TickCount64 < deadline)
                if (ScriptManager.Cancellation.WaitHandle.WaitOne(50)) return false;

            return ShoppingManager.Finished && ShoppingManager.LastRunSucceeded && IsBusy && Game.Ready;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Stop()
    {
        IsBusy = false;
    }

    #endregion Methods
}

