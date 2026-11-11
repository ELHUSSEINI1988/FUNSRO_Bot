using System;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Core.Objects;

namespace FunSro.Protection.Components.Town;

/// <summary>
///     Handles the "training time is over" (black fatigue) state: stops the bot, returns to town
///     and optionally switches to another character configuration.
/// </summary>
internal static class FatigueActionHandler
{
    private const int ReturnRetryInterval = 2000;
    private const int ReturnTeleportTimeout = 30000;
    private const int MaxReturnAttempts = 3;

    private static readonly object Sync = new();

    private static bool _blackHandled;
    private static bool _returnPending;
    private static bool _returnAccepted;
    private static int _returnAttempts;
    private static int _nextReturnAttemptTick;
    private static int _returnAcceptedTick;

    /// <summary>
    ///     Subscribes the required events.
    /// </summary>
    public static void Initialize()
    {
        EventManager.SubscribeEvent("OnTick", OnTick);
        EventManager.SubscribeEvent("OnTeleportComplete", OnTeleportComplete);
        EventManager.SubscribeEvent("OnEnterGame", ResetSession);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", ResetSession);
    }

    private static void OnTick()
    {
        lock (Sync)
        {
            if (!Game.Ready || Game.Player == null)
                return;

            var snapshot = Game.Fatigue.GetSnapshot();
            if (snapshot.State == FatigueBonusState.Unknown)
                return;

            if (snapshot.State != FatigueBonusState.Black)
            {
                _blackHandled = false;
                ClearPendingReturn();
                return;
            }

            if (_returnPending)
            {
                ProcessPendingReturn();
                return;
            }

            if (_blackHandled || Kernel.Bot == null || !Kernel.Bot.Running)
                return;

            var stopOnFatigueBlack = PlayerConfig.Get<bool>("FunSro.Protection.checkStopOnFatigueBlack");
            var switchConfigurationOnFatigueBlack = PlayerConfig.Get<bool>(
                "FunSro.Protection.checkSwitchConfigurationOnFatigueBlack"
            );

            if (stopOnFatigueBlack)
            {
                _blackHandled = true;
                StartReturnAndStop();
            }
            else if (switchConfigurationOnFatigueBlack)
            {
                _blackHandled = true;
                StartConfigurationSwitch();
            }
        }
    }

    private static void StartReturnAndStop()
    {
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.9681f8b64e", "[Fatigue] Black time reached; stopping Training and preparing return."));
        Kernel.Bot.Stop();

        if (AbstractTownHandler.PlayerInTownScriptRegion())
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.cb82a8d81c", "[Fatigue] Character in town; Training stopped."));
            return;
        }

        _returnPending = true;
        _returnAccepted = false;
        _returnAttempts = 0;
        _nextReturnAttemptTick = Kernel.TickCount;
        _returnAcceptedTick = 0;

        ProcessPendingReturn();
    }

    private static void ProcessPendingReturn()
    {
        if (AbstractTownHandler.PlayerInTownScriptRegion())
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.7fb0c4ab10", "[Fatigue] Returned to town; Training stopped."));
            ClearPendingReturn();
            return;
        }

        var tickCount = Kernel.TickCount;

        if (_returnAccepted)
        {
            if (tickCount - _returnAcceptedTick < ReturnTeleportTimeout)
                return;

            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.50de3fa60a", "[Fatigue] Return timed out; Training remains stopped in place."));
            ClearPendingReturn();
            return;
        }

        if (tickCount < _nextReturnAttemptTick)
            return;

        _returnAttempts++;

        if (Game.Player.UseReturnScroll())
        {
            _returnAccepted = true;
            _returnAcceptedTick = tickCount;
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.19441d34c4", "[Fatigue] Return scroll used; waiting for teleport."));
            return;
        }

        if (_returnAttempts >= MaxReturnAttempts)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.682cc1d687", "[Fatigue] Return scroll failed after 3 attempts; Training stopped."));
            ClearPendingReturn();
            return;
        }

        _nextReturnAttemptTick = tickCount + ReturnRetryInterval;
        Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.76b8f7949e", "[Fatigue] Return unavailable; retry pending ({0}/{1}).", _returnAttempts, MaxReturnAttempts));
    }

    private static void StartConfigurationSwitch()
    {
        var target = PlayerConfig.Get<string>("FunSro.Protection.fatigueBlackTargetConfiguration", string.Empty)?.Trim();

        var resolved = PlayerConfig
            .GetConfigurations()
            .FirstOrDefault(configuration => configuration.Equals(target, StringComparison.OrdinalIgnoreCase));

        Kernel.Bot.Stop();

        if (string.IsNullOrWhiteSpace(resolved))
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.6e2336f8e2", "[Fatigue] Configuration missing; Training stopped."));
            return;
        }

        if (resolved.Equals(PlayerConfig.SelectedConfiguration, StringComparison.OrdinalIgnoreCase))
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.4a86cae1cd", "[Fatigue] Destination configuration in use; Training stopped."));
            return;
        }

        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.21be610d3c", "[Fatigue] Switching configuration to [{0}]...", resolved));
        EventManager.FireEvent("OnRequestCharacterConfigurationSwitch", resolved);
    }

    private static void OnTeleportComplete()
    {
        lock (Sync)
        {
            if (!_returnPending || !_returnAccepted)
                return;

            if (AbstractTownHandler.PlayerInTownScriptRegion())
                Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.7fb0c4ab10", "[Fatigue] Returned to town; Training stopped."));
            else
                Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.FatigueActionHandler.f55180bf31", "[Fatigue] Teleport finished; town position unconfirmed, Training stopped."));

            ClearPendingReturn();
        }
    }

    private static void ResetSession()
    {
        lock (Sync)
        {
            _blackHandled = false;
            ClearPendingReturn();
        }
    }

    private static void ClearPendingReturn()
    {
        _returnPending = false;
        _returnAccepted = false;
        _returnAttempts = 0;
        _nextReturnAttemptTick = 0;
        _returnAcceptedTick = 0;
    }
}
