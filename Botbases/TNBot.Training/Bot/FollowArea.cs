using System;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Objects;
using TNBot.Core.Objects.Spawn;

namespace TNBot.Training.Bot;

/// <summary>
///     Resolves the "follow this player" mode: the training area follows a configured party member.
/// </summary>
internal static class FollowArea
{
    private static int _nextWaitingStatusTick;

    public static bool Enabled => PlayerConfig.Get<int>("TNBot.Party.FollowMode", 0) == 2;

    public static bool TryGetTarget(out SpawnedPlayer target)
    {
        target = null;

        if (!Enabled || !Game.Ready || Game.Player == null)
            return false;

        var name = PlayerConfig.Get<string>("TNBot.Party.FollowPlayerName", string.Empty)?.Trim();

        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, Game.Player.Name, StringComparison.OrdinalIgnoreCase))
            return false;

        target = SpawnManager.GetEntity<SpawnedPlayer>(player =>
            string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase)
        );

        return target != null;
    }

    public static bool TryGetArea(out Area area)
    {
        area = default;

        if (!TryGetTarget(out var target))
            return false;

        area = new Area(
            "Follow",
            target.Position,
            Math.Clamp(PlayerConfig.Get<int>("TNBot.Party.FollowRadius", 10), 5, 100)
        );

        return true;
    }

    public static void ShowWaitingStatus()
    {
        if (Kernel.TickCount < _nextWaitingStatusTick)
            return;

        _nextWaitingStatusTick = Kernel.TickCount + 5000;
        Log.Status(TNBot.Core.Components.LanguageManager.Text("Legacy.FollowArea.7d265468d9", "Waiting for designated character nearby..."));
    }
}
