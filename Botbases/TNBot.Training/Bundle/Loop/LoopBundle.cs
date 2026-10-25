using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TNBot.Core;
using TNBot.Core.Client;
using TNBot.Core.Components;
using TNBot.Core.Objects;

namespace TNBot.Training.Bundle.Loop;

/// <summary>
///     Handles the "return to training area" loop: town script, reverse scroll, walkback script or auto-routing.
/// </summary>
internal class LoopBundle : IBundle
{
    private const int ReverseTeleportTimeout = 20000;
    private const int ReverseInventorySyncTimeout = 10000;
    private const int ReverseUseRetryInterval = 750;
    private const int ReverseMallCooldown = 5000;
    private const int MaxAutoRouteAttempts = 3;
    private const double ArrivedDistance = 80;

    private bool _townScriptCompleted;
    private bool _startedFromTown;
    private bool _waitingForTownSkipDelay;
    private int _townSkipDelayStartedAt;
    private int _townSkipDelay;

    private bool _reverseAttempted;
    private bool _waitingForReverseTeleport;
    private int _reverseTeleportStartedAt;
    private int _reverseInventorySyncStartedAt;
    private int _nextReverseUseAttemptAt;
    private bool _reverseInventorySyncWaitLogged;
    private bool _reverseMallWaitLogged;

    /// <summary>
    ///     When the configured point (last death / last recall) is not available on the server,
    ///     the other point is tried once before falling back to the walkback route.
    /// </summary>
    private bool _reverseUseFallbackDestination;

    /// <summary>
    ///     Set when the player died during the current session so the reverse scroll is used
    ///     even when the town has no recorded town script.
    /// </summary>
    private bool _returnFromDeath;

    private bool _returnBlocked;
    private bool _returnWarningShown;

    private bool _autoRouteRetryPending;
    private bool _waitingForRouteAction;
    private int _autoRouteAttempts;

    public LoopConfig Config { get; private set; }

    public bool Running { get; private set; }

    public bool TownscriptRunning { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether training should be suppressed while the loop is handling a return.
    /// </summary>
    public bool SuppressTraining =>
        Running
        || _waitingForTownSkipDelay
        || _waitingForReverseTeleport
        || _returnBlocked
        || _autoRouteRetryPending
        || _reverseInventorySyncStartedAt != 0;

    public void Invoke()
    {
        if (!Running)
            return;

        if (Config.UseSpeedDrug && !TownscriptRunning)
        {
            if (!Game.Player.State.ActiveBuffs.Any(skill => skill.Record.Params.Contains(1752396901)))
            {
                var item = Game.Player.Inventory.GetItem(
                    new TypeIdFilter(3, 3, 13, 1),
                    candidate => candidate.Record.Desc1.Contains("_SPEED_")
                );

                item?.Use();
            }
        }

        if (Config.UseVehicle && !Game.Player.HasActiveVehicle && !Game.Player.IsInDungeon)
        {
            Game.Player.SummonVehicle();

            //Wait for the vehicle to spawn
            Thread.Sleep(1000);
        }

        //We don't need to use buffs in town...
        if (Config.CastBuffs && !TownscriptRunning)
            Bundles.Buff.Invoke();
    }

    public void Refresh()
    {
        var reverseSelection = PlayerConfig.Get<int>("TNBot.Training.comboReverseDestination", 0);

        Config = new LoopConfig
        {
            WalkScript = PlayerConfig.Get<string>("TNBot.Walkback.File", null),
            UseSpeedDrug = PlayerConfig.Get<bool>("TNBot.Training.checkUseSpeedDrug", false),
            UseVehicle = PlayerConfig.Get<bool>("TNBot.Training.checkUseMount", true),
            CastBuffs = PlayerConfig.Get<bool>("TNBot.Training.checkCastBuffs", true),
            UseReverse = PlayerConfig.Get<bool>("TNBot.Training.checkBoxUseReverse", false),
            SkipTownNpcs = PlayerConfig.Get<bool>("TNBot.Training.checkSkipTownNpcs", false),
            UseAutoRoute = PlayerConfig.Get<bool>("TNBot.Training.checkAutoRoute", false),
            ReverseDestination =
                reverseSelection == 1
                    ? ReverseDestination.LastRecallPosition
                    : ReverseDestination.LastDeathPosition,
        };

        if (_returnBlocked && (Config.UseReverse || HasWalkbackScript() || Config.UseAutoRoute))
        {
            _returnBlocked = false;
            _returnWarningShown = false;
        }
    }

    public void Stop()
    {
        if (ScriptManager.Running)
            ScriptManager.Stop();

        if (ShoppingManager.Running)
            ShoppingManager.Stop();

        Running = false;
        ResetReturnState();
    }

    public void Start()
    {
        if (
            !Game.Ready
            || Game.Player.Teleportation != null
            || Game.Player.State.LifeState == LifeState.Dead
            || Game.Player.Exchanging
            || Game.Player.State.ScrollState == ScrollState.NormalScroll
            || Game.Player.State.ScrollState == ScrollState.ThiefScroll
        )
            return;

        if (Running || _returnBlocked)
            return;

        if (_waitingForReverseTeleport)
        {
            if (Kernel.TickCount - _reverseTeleportStartedAt < ReverseTeleportTimeout)
                return;

            _waitingForReverseTeleport = false;
            _reverseTeleportStartedAt = 0;
            Log.Warn("[Về bãi] Bùa Phản Hồi không dịch chuyển trong thời gian chờ; chuyển sang lộ trình chạy bộ.");
        }

        _autoRouteRetryPending = false;
        Running = true;

        try
        {
            Refresh();

            if (Game.Player.Untouchable)
            {
                if (Config.SkipTownNpcs && Config.UseReverse)
                    CheckForTownScript();

                return;
            }

            CheckForTownScript();
        }
        finally
        {
            Running = false;
        }
    }

    /// <summary>
    ///     Called when the player died. The bot will use the reverse scroll as soon as the
    ///     character is resurrected, even if the town has no recorded town script.
    /// </summary>
    public void OnPlayerDied()
    {
        if (!Kernel.Bot.Running)
            return;

        ResetReturnState();
        _returnFromDeath = true;
        Log.Notify("[Về bãi] Nhân vật đã chết; khi hồi sinh sẽ dùng Bùa Dịch Chuyển Phản Hồi để về bãi.");
    }

    /// <summary>
    ///     Called when an in-game teleport completed.
    /// </summary>
    public void OnTeleportComplete()
    {
        if (_waitingForReverseTeleport)
        {
            _waitingForReverseTeleport = false;
            _reverseTeleportStartedAt = 0;
            _returnFromDeath = false;

            if (GetTrainingAreaPosition().DistanceToPlayer() <= ArrivedDistance)
            {
                Log.Notify("[Về bãi] Dịch chuyển thành công, tiếp tục train.");
                ResetReturnState();
                return;
            }

            Log.Warn("[Về bãi] Điểm dịch chuyển chưa tới khu vực luyện; sẽ dùng lộ trình chạy bộ.");
        }
    }

    /// <summary>
    ///     Called every tick while the character is inside the training area. Clears a stale
    ///     return state (for example when the reverse scroll landed us next to the area).
    /// </summary>
    public void MarkTrainingAreaReached()
    {
        if (
            !_returnFromDeath
            && !_townScriptCompleted
            && !_startedFromTown
            && !_reverseAttempted
            && !_waitingForReverseTeleport
            && !_returnBlocked
            && !_autoRouteRetryPending
            && !_waitingForTownSkipDelay
        )
            return;

        ResetReturnState();
    }

    /// <summary>
    ///     Checks for the town script of the current region.
    /// </summary>
    public void CheckForTownScript()
    {
        if (ScriptManager.Running)
            return;

        if (!_townScriptCompleted)
        {
            var townScript = Path.Combine(
                ScriptManager.InitialDirectory,
                "Towns",
                Game.Player.Movement.Source.Region + ".rbs"
            );

            if (File.Exists(townScript))
            {
                if (PlayerConfig.Get<bool>("TNBot.Protection.checkStopBotOnReturnToTown", false))
                {
                    Kernel.Bot.Stop();
                    return;
                }

                _startedFromTown = true;

                if (Config.SkipTownNpcs)
                {
                    if (!_waitingForTownSkipDelay)
                    {
                        _waitingForTownSkipDelay = true;
                        _townSkipDelayStartedAt = Kernel.TickCount;
                        _townSkipDelay = Random.Shared.Next(1000, 2001);

                        Log.Notify(
                            $"[Về bãi] Bỏ qua toàn bộ NPC tại thành; chờ {(double)_townSkipDelay / 1000:0.0} giây trước khi dùng bùa."
                        );
                        return;
                    }

                    if (Kernel.TickCount - _townSkipDelayStartedAt < _townSkipDelay)
                        return;

                    _waitingForTownSkipDelay = false;
                }
                else
                {
                    Log.Notify("Đang tải script tại thành...");
                    TownscriptRunning = true;
                    ScriptManager.Load(townScript);
                    ScriptManager.RunScript(false, false);
                    TownscriptRunning = false;

                    if (!Kernel.Bot.Running)
                        return;
                }
            }

            _townScriptCompleted = true;
        }

        // The reverse scroll is the primary way back to the training area: it works even when
        // the town has no recorded script and when the NavMesh cannot connect town to field.
        if (TryUseReverseScroll())
            return;

        if (_waitingForReverseTeleport)
            return;

        CheckForWalkbackScript(_startedFromTown);
    }

    /// <summary>
    ///     Checks for the walkback script; falls back to auto-routing when enabled and no script exists.
    /// </summary>
    public void CheckForWalkbackScript(bool startFromTown = false)
    {
        if (Game.Player.Untouchable || ScriptManager.Running || !Kernel.Bot.Running)
            return;

        if (!HasWalkbackScript())
        {
            if (Config.UseAutoRoute)
            {
                RunAutoRoute();
                return;
            }

            BlockReturnToTraining("Không có lộ trình quay lại bãi luyện.");
            return;
        }

        Invoke();
        Log.NotifyLang("LoadingWalkScript", Config.WalkScript);

        ScriptManager.Load(Config.WalkScript);
        ScriptManager.RunScript(!startFromTown, false);

        if (GetTrainingAreaPosition().DistanceToPlayer() <= ArrivedDistance)
        {
            Log.Notify("[Về bãi] Đã đến khu vực luyện, tiếp tục train.");
            ResetReturnState();
            return;
        }

        BlockReturnToTraining("Lộ trình đã kết thúc nhưng nhân vật chưa tới khu vực luyện.");
    }

    /// <summary>
    ///     Resets the loop state when a new training area is selected.
    /// </summary>
    public void PrepareForNewTrainingArea()
    {
        _townScriptCompleted = false;
        _startedFromTown = false;
        _returnBlocked = false;
        _returnWarningShown = false;
        ResetReturnState();
    }

    private bool HasWalkbackScript()
    {
        return !string.IsNullOrWhiteSpace(Config?.WalkScript) && File.Exists(Config.WalkScript);
    }

    private Position GetTrainingAreaPosition()
    {
        return Kernel.Bot?.Botbase?.Area.Position ?? Game.Player.Movement.Source;
    }

    private void RunAutoRoute()
    {
        if (!PrepareAutoRouteMovement())
            return;

        var source = Game.Player.Movement.Source;
        var destination = GetTrainingAreaPosition();

        Log.Notify($"[Về bãi] Đang tính đường từ {source} tới {destination}...");

        if (!AutoRoutePathfinder.TryBuild(source, destination, out var route, out var error))
        {
            BlockReturnToTraining("Tự tìm đường thất bại: " + error);
            return;
        }

        if (route.Count == 0)
        {
            BlockReturnToTraining("Tự tìm đường không tạo được điểm di chuyển hợp lệ.");
            return;
        }

        _autoRouteAttempts++;
        Log.Notify($"[Về bãi] Đã tạo lộ trình tự động gồm {route.Count} chặng; bắt đầu di chuyển.");

        ScriptManager.Load(route.Select(AutoRoutePathfinder.ToMoveCommand).ToArray());
        ScriptManager.RunScript(false, false);

        if (GetTrainingAreaPosition().DistanceToPlayer() <= ArrivedDistance)
        {
            Log.Notify("[Về bãi] Đã đến khu vực luyện bằng lộ trình tự động, tiếp tục train.");
            ResetReturnState();
            return;
        }

        if (_autoRouteAttempts >= MaxAutoRouteAttempts)
        {
            BlockReturnToTraining("Đã thử tự tìm đường 3 lần nhưng nhân vật chưa tới khu vực luyện.");
            return;
        }

        _autoRouteRetryPending = true;
        Log.Warn($"[Về bãi] Chưa tới bãi; sẽ tính lại đường ({_autoRouteAttempts}/{MaxAutoRouteAttempts}).");
    }

    private bool PrepareAutoRouteMovement()
    {
        if (Game.Player.Movement.Moving)
            Game.Player.StopMoving();

        Invoke();

        if (!Game.Player.InAction)
        {
            _waitingForRouteAction = false;
            return true;
        }

        _autoRouteRetryPending = true;

        if (!_waitingForRouteAction)
        {
            _waitingForRouteAction = true;
            Log.Notify("[Về bãi] Đang hoàn tất buff trước khi tiếp tục di chuyển.");
        }

        return false;
    }

    private bool TryUseReverseScroll()
    {
        if (!Config.UseReverse || _reverseAttempted)
            return false;

        // Try the reverse scroll whenever the character is returning from town. A recorded
        // town script is no longer required: many servers do not ship one, but the reverse
        // scroll is still the fastest (and sometimes the only) way back to the field.
        if (!_startedFromTown && !_returnFromDeath && !IsInTownRegion())
            return false;

        var now = Kernel.TickCount;

        if (_reverseInventorySyncStartedAt == 0)
            _reverseInventorySyncStartedAt = now;

        // The inventory is sent asynchronously after a respawn; retry for a short while
        // instead of treating the first missing item as "no reverse scroll".
        if (now < _nextReverseUseAttemptAt)
            return true;

        _nextReverseUseAttemptAt = now + ReverseUseRetryInterval;

        // Do not race a buff/skill: the server may reject the item use while an action
        // is still running. Wait for the action to finish (within the sync timeout).
        if (Game.Player.InAction && now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
            return true;

        var item = Game.Player.Inventory.GetItem(new TypeIdFilter(3, 3, 3, 3));
        if (item == null)
        {
            if (now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
            {
                LogReverseInventorySyncWait();
                return true;
            }

            _reverseAttempted = true;
            _reverseUseFallbackDestination = false;
            ResetReverseAttemptState();
            Log.Warn("[Về bãi] Không có Bùa Dịch Chuyển Phản Hồi trong túi; chuyển sang lộ trình chạy bộ.");
            return false;
        }

#if !LITE
        // Reserve the inventory for the VIP repair mall so both features do not fight over item usage.
        if (!VipRepairMall.TryReserveInventoryAction(ReverseMallCooldown))
        {
            if (now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
            {
                LogReverseMallWait();
                return true;
            }

            _reverseAttempted = true;
            _reverseUseFallbackDestination = false;
            ResetReverseAttemptState();
            Log.Warn("[Về bãi] Hệ thống Item Mall đang bận; chuyển sang lộ trình chạy bộ.");
            return false;
        }
#endif

        _reverseMallWaitLogged = false;

        var reverseDestination = GetReverseDestination();
        var destination = GetReverseDestinationName(reverseDestination);

        if (item.UseTo((byte)reverseDestination, -1))
        {
            _reverseAttempted = true;
            _returnFromDeath = false;
            _reverseUseFallbackDestination = false;
            ResetReverseAttemptState();
            _waitingForReverseTeleport = true;
            _reverseTeleportStartedAt = Kernel.TickCount;

            Log.Notify($"[Về bãi] Đã dùng bùa phản hồi tới {destination}; chờ dịch chuyển.");
            return true;
        }

        if (now - _reverseInventorySyncStartedAt < ReverseInventorySyncTimeout)
        {
            LogReverseInventorySyncWait();
            return true;
        }

        if (!_reverseUseFallbackDestination)
        {
            // The server could not use the selected point (for example: the character never
            // registered a recall point). Try the other point once before giving up.
            _reverseUseFallbackDestination = true;
            _reverseAttempted = false;
            _reverseInventorySyncStartedAt = now;
            _nextReverseUseAttemptAt = now + ReverseUseRetryInterval;
            _reverseInventorySyncWaitLogged = false;
            _reverseMallWaitLogged = false;

            Log.Warn(
                $"[Về bãi] Không dùng được bùa tới {destination}; thử {GetReverseDestinationName(GetReverseDestination())}..."
            );
            return true;
        }

        _reverseAttempted = true;
        _reverseUseFallbackDestination = false;
        ResetReverseAttemptState();
        Log.Warn("[Về bãi] Không thể dùng Bùa Dịch Chuyển Phản Hồi; chuyển sang lộ trình chạy bộ.");
        return false;
    }

    private ReverseDestination GetReverseDestination()
    {
        if (!_reverseUseFallbackDestination)
            return Config.ReverseDestination;

        return Config.ReverseDestination == ReverseDestination.LastRecallPosition
            ? ReverseDestination.LastDeathPosition
            : ReverseDestination.LastRecallPosition;
    }

    private static string GetReverseDestinationName(ReverseDestination destination)
    {
        return destination == ReverseDestination.LastRecallPosition
            ? "điểm dịch chuyển cuối"
            : "điểm chết gần nhất";
    }

    private static bool IsInTownRegion()
    {
        return RegionInfoManager.IsTownRegion(Game.Player.Movement.Source.Region);
    }

    private void LogReverseInventorySyncWait()
    {
        if (_reverseInventorySyncWaitLogged)
            return;

        _reverseInventorySyncWaitLogged = true;
        Log.Notify("[Về bãi] Bùa Phản Hồi chưa dùng được (đang buff/đồng bộ túi); sẽ thử lại...");
    }

    private void LogReverseMallWait()
    {
        if (_reverseMallWaitLogged)
            return;

        _reverseMallWaitLogged = true;
        Log.Notify("[Về bãi] Đang chờ hệ thống tự mua/hồi đồ tại Item Mall; sẽ thử lại bùa phản hồi sau.");
    }

    private void ResetReverseAttemptState()
    {
        _reverseInventorySyncStartedAt = 0;
        _nextReverseUseAttemptAt = 0;
        _reverseInventorySyncWaitLogged = false;
        _reverseMallWaitLogged = false;
    }

    private void BlockReturnToTraining(string reason)
    {
        _returnBlocked = true;
        _autoRouteRetryPending = false;

        if (_returnWarningShown)
            return;

        _returnWarningShown = true;
        Log.Warn("[Về bãi] " + reason + " Bot tạm dừng tại thành.");
    }

    private void ResetReturnState()
    {
        _townScriptCompleted = false;
        _startedFromTown = false;
        _waitingForTownSkipDelay = false;
        _townSkipDelayStartedAt = 0;
        _townSkipDelay = 0;
        _reverseAttempted = false;
        _waitingForReverseTeleport = false;
        _reverseTeleportStartedAt = 0;
        _reverseUseFallbackDestination = false;
        _returnFromDeath = false;
        _returnBlocked = false;
        _returnWarningShown = false;
        _autoRouteRetryPending = false;
        _autoRouteAttempts = 0;
        _waitingForRouteAction = false;
        ResetReverseAttemptState();
    }
}
