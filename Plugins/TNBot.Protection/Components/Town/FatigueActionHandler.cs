using System;
using System.Linq;
using TNBot.Core;
using TNBot.Core.Event;
using TNBot.Core.Objects;

namespace TNBot.Protection.Components.Town;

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

            var stopOnFatigueBlack = PlayerConfig.Get<bool>("TNBot.Protection.checkStopOnFatigueBlack");
            var switchConfigurationOnFatigueBlack = PlayerConfig.Get<bool>(
                "TNBot.Protection.checkSwitchConfigurationOnFatigueBlack"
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
        Log.Notify("[Hết giờ train] Đã sang Giờ Đen; dừng bot và chuẩn bị về thành.");
        Kernel.Bot.Stop();

        if (AbstractTownHandler.PlayerInTownScriptRegion())
        {
            Log.Notify("[Hết giờ train] Nhân vật đang ở thành; bot đã dừng.");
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
            Log.Notify("[Hết giờ train] Đã về thành; bot đang dừng.");
            ClearPendingReturn();
            return;
        }

        var tickCount = Kernel.TickCount;

        if (_returnAccepted)
        {
            if (tickCount - _returnAcceptedTick < ReturnTeleportTimeout)
                return;

            Log.Warn("[Hết giờ train] Quá thời gian chờ về thành; bot vẫn dừng tại chỗ.");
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
            Log.Notify("[Hết giờ train] Đã dùng phù về thành; đang chờ dịch chuyển hoàn tất.");
            return;
        }

        if (_returnAttempts >= MaxReturnAttempts)
        {
            Log.Warn("[Hết giờ train] Không thể dùng phù về thành sau 3 lần thử; bot vẫn dừng tại chỗ.");
            ClearPendingReturn();
            return;
        }

        _nextReturnAttemptTick = tickCount + ReturnRetryInterval;
        Log.Warn($"[Hết giờ train] Chưa thể dùng phù về thành; sẽ thử lại ({_returnAttempts}/{MaxReturnAttempts}).");
    }

    private static void StartConfigurationSwitch()
    {
        var target = PlayerConfig.Get<string>("TNBot.Protection.fatigueBlackTargetConfiguration", string.Empty)?.Trim();

        var resolved = PlayerConfig
            .GetConfigurations()
            .FirstOrDefault(configuration => configuration.Equals(target, StringComparison.OrdinalIgnoreCase));

        Kernel.Bot.Stop();

        if (string.IsNullOrWhiteSpace(resolved))
        {
            Log.Warn("[Hết giờ train] Cấu hình chuyển đổi không còn tồn tại; bot đã dừng.");
            return;
        }

        if (resolved.Equals(PlayerConfig.SelectedConfiguration, StringComparison.OrdinalIgnoreCase))
        {
            Log.Warn("[Hết giờ train] Cấu hình đích đang được sử dụng; bot đã dừng để tránh tiếp tục train.");
            return;
        }

        Log.Notify($"[Hết giờ train] Đang chuyển sang cấu hình [{resolved}]...");
        EventManager.FireEvent("OnRequestCharacterConfigurationSwitch", resolved);
    }

    private static void OnTeleportComplete()
    {
        lock (Sync)
        {
            if (!_returnPending || !_returnAccepted)
                return;

            if (AbstractTownHandler.PlayerInTownScriptRegion())
                Log.Notify("[Hết giờ train] Đã về thành; bot đang dừng.");
            else
                Log.Warn("[Hết giờ train] Dịch chuyển đã hoàn tất nhưng chưa xác nhận được vị trí thành; bot vẫn dừng.");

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
