using System;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.Training.Bundle;

namespace FunSro.Training.Bot;

internal class Botbase
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Botbase" /> class.
    /// </summary>
    public Botbase()
    {
        EventManager.SubscribeEvent("OnSetTrainingArea", Reload);
        EventManager.SubscribeEvent("OnTrainingCombatEvidence",
            new Action<uint, uint, uint, int, bool, long>((_, skill, target, damage, fatal, _) =>
            {
                if (damage > 0 || fatal)
                    PacketManager.ObserveSkillProgress(Kernel.Proxy?.Server, skill, target, completed: true);
            }));
        EventManager.SubscribeEvent("OnAddBuff", new Action<FunSro.Core.Objects.Skill.SkillInfo>(buff =>
            PacketManager.ObserveSkillProgress(Kernel.Proxy?.Server, buff.Id, Game.Player?.UniqueId ?? 0, completed: true)));
    }

    /// <summary>
    ///     Gets the area.
    /// </summary>
    /// <value>
    ///     The area.
    /// </value>
    public Area Area { get; private set; }

    /// <summary>
    ///     Reloads this instance by re-reading the configuration.
    /// </summary>
    public void Reload()
    {
        if (FollowArea.Enabled && FollowArea.TryGetArea(out var followArea))
        {
            Area = followArea;
            return;
        }

        Area = new Area
        {
            Position = new Position(
                PlayerConfig.Get<ushort>("FunSro.Area.Region"),
                PlayerConfig.Get<float>("FunSro.Area.X"),
                PlayerConfig.Get<float>("FunSro.Area.Y"),
                PlayerConfig.Get<float>("FunSro.Area.Z")
            ),
            Radius = Math.Clamp(PlayerConfig.Get("FunSro.Area.Radius", 50), 5, 100),
        };
    }

    /// <summary>
    ///     Ticks this instance.
    /// </summary>
    public void Tick()
    {
        if (!Kernel.Bot.Running)
            return;

        var grace = Math.Clamp(PlayerConfig.Get("FunSro.Training.ActionRecoveryGraceMs", 8000), 5000, 30000);
        if (PacketManager.TryBeginTrainingActionRecovery(grace, out var skill, out var target, out var exhausted))
        {
            var player = Game.Player;
            var owner = Kernel.Proxy?.Server;
            var run = Kernel.Bot.TokenSource;
            if (!player.InAction && !PacketManager.HasPendingAction(owner)) return;
            WaypointPositions.Snapshot(player, Kernel.Proxy, owner, $"SkillNoProgress:{skill}/{target}", "Bounded native action recovery");
            Log.Warn($"[Training] No native progress after the skill window; skill={skill}; target={target}; recoveryBudgetExhausted={exhausted}.");
            bool cancelled = !exhausted && !run.IsCancellationRequested && owner != null
                && SkillManager.CancelAction(owner, player, run.Token);
            if (!Game.Ready || !ReferenceEquals(Game.Player, player) || !ReferenceEquals(Kernel.Proxy?.Server, owner)
                || !ReferenceEquals(Kernel.Bot.TokenSource, run) || run.IsCancellationRequested) return;
            if (player.InAction || PacketManager.HasPendingAction(owner) || exhausted)
            {
                Log.Warn("[Training] Recovery unavailable or native cancellation unresolved; stopping without resubmission.");
                Kernel.Bot.StopRun(run);
                return;
            }
            if (cancelled && SpawnManager.GetEntity<SpawnedMonster>(target) is { } blocked
                && blocked.State.LifeState == LifeState.Alive && Area.IsInSight(blocked)
                && Bundles.Movement.HandleTargetObstacle(blocked))
                return;
            if (cancelled) Bundles.Target.SkipStalledTarget(target);
            Log.Notify("[Training] Native action ended; re-evaluating Training on the next tick.");
            return;
        }

        //Follow mode: the training area is the configured party member, not a fixed spot.
        if (FollowArea.Enabled)
        {
            if (FollowArea.TryGetArea(out var followedArea))
                Area = followedArea;
            else
            {
                FollowArea.ShowWaitingStatus();
                return;
            }
        }

        if (Game.Player.HasActiveVehicle)
        {
            Game.Player.Vehicle.Dismount();
            Thread.Sleep(1000);
        }

        //Wait for the pickup manager to finish
        if (PickupManager.RunningPlayerPickup)
            return;

        if (
            Bundles.Loop.Config.UseSpeedDrug
            && Game.Player.State.ActiveBuffs.FindIndex(p => p.Record.Params.Contains(1752396901)) < 0
        )
        {
            var item = Game.Player.Inventory.GetItem(
                new TypeIdFilter(3, 3, 13, 1),
                p => p.Record.Desc1.Contains("_SPEED_")
            );
            item?.Use();
        }

        var noAttack = PlayerConfig.Get("FunSro.Skills.checkBoxNoAttack", false);

        //Check for protection
        Bundles.Protection.Invoke();

        //Resurrect party members if needed
        Bundles.Resurrect.Invoke();

        //Cast buffs
        Bundles.Buff.Invoke();

        // Buff the configured party members if needed
        Bundles.PartyBuff.Invoke();

        //Loot items
        Bundles.Loot.Invoke();

        //Select next target
        if (!noAttack)
            Bundles.Target.Invoke();
        if (!Kernel.Bot.Running) return;

        //Check for berzerk
        Bundles.Berzerk.Invoke();

        //Cast skill against enemy
        if (!noAttack)
            Bundles.Attack.Invoke();

        //Move around (maybe)
        Bundles.Movement.Invoke();
    }
}
