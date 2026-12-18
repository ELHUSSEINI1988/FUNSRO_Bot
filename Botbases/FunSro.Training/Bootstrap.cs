using System;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Network;
using FunSro.Core.Plugins;
using FunSro.Training.Bot;
using FunSro.Training.Bundle;
using FunSro.Training.Components;
using FunSro.Training.Subscriber;

namespace FunSro.Training;

public class Bootstrap : IBotbase
{
    private long _blockedCombatItemSince;
    private System.Threading.CancellationTokenSource _blockedCombatItemRun;

    /// <inheritdoc />
    public string Author => "RSBot Team";

    /// <inheritdoc />
    public string Description => "Botbase focused on training in the best areas of the game.";

    /// <inheritdoc />
    public string Name => "FunSro.Training";

    /// <inheritdoc />
    public string Title => "Training";

    /// <inheritdoc />
    public string Version => "1.0.0";

    /// <inheritdoc />
    public bool Enabled { get; set; }

    /// <inheritdoc />
    public Area Area => Container.Bot.Area;

    internal static bool HasUnboundedAngleDrift(bool moving, bool hasDestination, Position source)
        => moving && !hasDestination && !source.Region.IsDungeon
            && (!float.IsFinite(source.XOffset) || !float.IsFinite(source.YOffset)
                || source.XOffset < -1920 || source.XOffset > 3840
                || source.YOffset < -1920 || source.YOffset > 3840);

    internal static bool NeedsWalkback(double distance, int radius, bool inTown)
        => inTown || distance > Math.Max(1, radius);

    internal static bool HoldForPendingPetAction(object owner)
        => ItemUseEvidence.HasUnresolvedPetRequest(owner)
            && ItemUseEvidence.BlocksTrainingSkill(owner, allowStaleFellowPotion: true);

    /// <inheritdoc />
    public void Tick()
    {
        if (!Kernel.Bot.Running)
            return;

        if (!TrainingTrialGuard.Check())
            return;

        PacketManager.ReconcilePendingPetActions(Kernel.Proxy?.Server, Game.Player, Kernel.Bot.TokenSource.Token);
        if (HoldForPendingPetAction(Kernel.Proxy?.Server)) return;

        if (Game.Player.Exchanging)
            return;

        if (Game.Player.Untouchable)
            return;

        if (Game.Player.State.LifeState == LifeState.Dead)
            return;

        var area = Container.Bot.Area;
        var distanceToArea = area.Position.DistanceToPlayer();
        var inTown = FunSro.Core.Client.RegionInfoManager.IsTownRegion(Game.Player.Movement.Source.Region);
        // A parked Patrol keeps movement fenced, but it must never starve combat.
        // Fighting in place inside the camp is safe and lets native evidence settle it.
        var parkedCombatInPlace = Bundles.Movement.ParkedPatrol
            && !Game.Player.Movement.Moving
            && area.ContainsTrainingPosition(Game.Player.Position)
            && !inTown
            && !ScriptManager.Running && Game.Player.Teleportation == null;
        if (Bundles.Movement.HoldUnsettledMovement() && !parkedCombatInPlace)
            return;

        var movement = Game.Player.Movement;
        if (HasUnboundedAngleDrift(movement.Moving, movement.HasDestination, movement.Source))
        {
            Log.Warn("[Training] Unbounded angle movement has no verified position; stopping before issuing movement or combat.");
            Kernel.Bot.Stop();
            return;
        }

        Kernel.Bot.SetTrainingActionsAllowed(!Bundles.Movement.HasUnsettledMovement && !Bundles.Loop.WaitingForReturnPreflight);
        if (!Kernel.Bot.Running) return;
        var stationaryInsideCamp = !movement.Moving
            && area.ContainsTrainingPosition(Game.Player.Position)
            && !inTown
            && !ScriptManager.Running && Game.Player.Teleportation == null;
        Bundles.Loop.ResumeCombatFromItemWait(stationaryInsideCamp);

        var run = Kernel.Bot.TokenSource;
        var owner = Kernel.Proxy?.Server;
        var townReturnReason = Kernel.Bot.GetTownReturnReason(owner, run, Kernel.Bot.StopRevision);
        if (!string.IsNullOrEmpty(townReturnReason))
        {
            Bundles.Loop.Start("TownReturn:" + townReturnReason);
            return;
        }

        // Proximity alone cannot release an outstanding Return.
        if (Bundles.Loop.SuppressTraining)
        {
            Bundles.Loop.Start();
            return;
        }

        if (NeedsWalkback(distanceToArea, area.Radius, inTown))
        {
            Bundles.Loop.Start(inTown ? "TownDeparture" : "OutsideTrainingRadius");

            // Do not keep buffing/attacking while the loop is preparing or waiting for a
            // reverse teleport: the server rejects item use while another action runs.
            // Always return after starting travel, regardless of whether SuppressTraining
            // was set, to prevent training buffs outside the training area.
            return;
        }
        else
        {
            Bundles.Loop.MarkTrainingAreaReached();
        }

        if (Bundles.Loop.Running)
            return;

        //Nothing if in scroll state!
        if (
            Game.Player.State.ScrollState == ScrollState.NormalScroll
            || Game.Player.State.ScrollState == ScrollState.ThiefScroll
        )
            return;

        // Skill dispatch still checks the training area, movement and Return independently.
        // A stale targeted heal alone must never trip the global item-stall stop.
        var itemBlocksCombat = ItemUseEvidence.BlocksTrainingSkill(owner, allowStaleFellowPotion: true);
        if (!ReferenceEquals(_blockedCombatItemRun, run) || !itemBlocksCombat)
        {
            _blockedCombatItemRun = run;
            _blockedCombatItemSince = 0;
        }
        if (itemBlocksCombat)
        {
            var now = Environment.TickCount64;
            if (_blockedCombatItemSince == 0) _blockedCombatItemSince = now;
            if (now - _blockedCombatItemSince >= 15000 && run?.IsCancellationRequested == false)
            {
                Log.Warn("[Training.ItemPending] Skill admission remained blocked; stopping Training. "
                    + ItemUseEvidence.DescribePending(owner));
                Kernel.Bot.StopRun(run);
                return;
            }
        }

        try
        {
            Container.Bot.Tick();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex);
            Log.Warn("[Training] Exception stopped training: " + ex.GetType().FullName + "; stack=" + ex.StackTrace);
            Kernel.Bot.Stop();
        }
    }

    /// <inheritdoc />
    public Control View => Container.View;

    /// <inheritdoc />
    public void Start()
    {
        if (!Kernel.Bot.Botbase.Area.IsValidDestination())
        {
            Log.WarnLang("ConfigureTrainingAreaBeforeStartBot");
            Kernel.Bot.Stop();
        }

        //Already reloading when config saved via ConfigSubscriber
        //Bundles.Reload();
        //Container.Bot.Reload();
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (Container.Lock)
        {
            if (Game.Player?.InAction == true)
                SkillManager.CancelAction();

            Bundles.Stop();
        }
    }

    /// <inheritdoc />
    public void Translate()
    {
        LanguageManager.Translate(View, Kernel.Language);
        ((Views.Main)View).RefreshLocalization();
    }

    /// <inheritdoc />
    public void Initialize()
    {
        Container.Lock = new object();
        Container.Bot = new Botbase();

        //Initialize the bundle configurations, so they are never null before the first
        //"OnEnterGame" event (e.g. while the view's timer is already running).
        Bundles.Reload();

        TrainingTrialGuard.Initialize();
        BundleSubscriber.SubscribeEvents();
        ConfigSubscriber.SubscribeEvents();
        TeleportSubscriber.SubscribeEvents();

        ScriptManager.CommandHandlers.Add(new TrainingAreaScriptCommand());
        Log.Debug("[Training] Botbase registered to the kernel!");
    }

    /// <inheritdoc />
    public void Enable()
    {
        if (View != null)
            View.Enabled = true;
    }

    /// <inheritdoc />
    public void Disable()
    {
        if (View != null)
            View.Enabled = false;
    }
}
