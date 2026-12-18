using System;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.Core.Client.ReferenceObjects;

namespace FunSro.Training.Bundle.Loop;

internal static class WorldNavigationExecutor
{
    private static readonly object FenceSync=new();
    private static object PendingOwner;private static long PendingSerial;private static bool Pending;
    internal static bool TransitionUnresolved(object owner,long serial)
    {lock(FenceSync){if(!ReferenceEquals(owner,PendingOwner)||serial>PendingSerial){Pending=false;PendingOwner=owner;}return Pending;}}
    internal static bool ReserveTransition(object owner,long serial)
    {lock(FenceSync){if(owner==null||TransitionUnresolved(owner,serial))return false;PendingOwner=owner;PendingSerial=serial;Pending=true;return true;}}
    internal static bool FeeAllowed(int fee,long spent,int budget,ulong gold)
        => FitsRemainingBudget(fee, spent, budget) && gold >= (ulong)fee;
    private static bool FitsRemainingBudget(int fee, long spent, int budget)
        => fee >= 0 && spent >= 0 && budget >= 0 && spent <= (long)budget - fee;
    private static bool CheckGold(IWorldTravelRuntime runtime, int fee, out string error)
    {
        var available = runtime.PlayerGold;
        error = available < (ulong)fee
            ? $"Insufficient Gold for NPC Teleport (required {fee:N0}, available {available:N0})."
            : null;
        return error == null;
    }
    internal static bool ArrivalAccepted(bool current,bool ready,bool changed,ushort region,ushort expected,double distance)
        =>current&&ready&&changed&&region==expected&&double.IsFinite(distance)&&distance>=0&&distance<=75;
    internal static bool Execute(WorldNavigationPlanner.Plan plan,Func<long> teleportSerial,out string error)
        => ExecuteCore(plan,new ProductionWorldTravelRuntime(),teleportSerial,out error);

    /// <summary>
    ///     Executes a rolling single-leg plan: dispatches movement immediately, then hands
    ///     back control to the caller so it can re-plan from the confirmed arrival position.
    ///     Returns <c>true</c> when the leg completed; <c>teleportOccurred</c> tells the
    ///     caller whether a gate crossing happened (requires a re-plan) or the destination
    ///     was reached by walking.
    /// </summary>
    internal static bool ExecuteFirstLeg(WorldNavigationPlanner.Plan plan, Func<long> teleportSerial,
        out bool teleportOccurred, out string error)
        => ExecuteFirstLegCore(plan, new ProductionWorldTravelRuntime(), teleportSerial,
            out teleportOccurred, out error);

    internal static bool ExecuteFirstLegCore(WorldNavigationPlanner.Plan plan, IWorldTravelRuntime rt,
        Func<long> teleportSerial, out bool teleportOccurred, out string error)
    {
        teleportOccurred = false;
        error = null;
        var travelId = Guid.NewGuid().ToString("N").Substring(0, 8);
        if (rt.Offline) { error = "Offline execution blocked"; Log.Notify($"[Travel] TRAVEL_BLOCKED id={travelId} reason=Offline"); return false; }
        var actor = rt.Actor;
        Log.Notify($"[Travel] LEG_START id={travelId} actor={actor} steps={plan.Steps.Count} fee={plan.Fee}");
        if (TransitionUnresolved(rt.Server, teleportSerial())) { error = "Earlier native NPC transition unresolved; no walking or duplicate request"; Log.Notify($"[Travel] LEG_CANCELLED id={travelId} reason=UnresolvedPriorTransition"); return false; }
        var unlimitedFees = rt.BoolConfig(WorldNavigationPlanner.UnlimitedFeesKey, false);
        long spent = 0;
        foreach (var step in plan.Steps)
        {
            if (!rt.Current || !rt.Ready || rt.Actor == null || rt.Actor != actor) { error = "World navigation identity/session/Stop changed"; Log.Notify($"[Travel] LEG_CANCELLED id={travelId} reason=SessionChanged"); return false; }
            if (step.Kind == "walk")
            {
                if (rt.PlayerPosition.Region.Id == step.To.Region.Id && !rt.PlayerMoving && rt.PlayerPosition.DistanceTo(step.To) <= 1) { Log.Notify($"[Travel] WALK_SEGMENT_SKIPPED id={travelId} region={step.To.Region.Id}"); continue; }
                if (!rt.PrepareFootTravel(out error)) { Log.Notify($"[Travel] LEG_FAILED id={travelId} reason=PrepareFootTravel:{error}"); return false; }
                Log.Notify($"[Travel] WALK_SEGMENT_START id={travelId} from={step.From.Region.Id} to={step.To.Region.Id}");
                if (!rt.RunWalkSegment(rt.MovementSource, step.To, out error)) { Log.Notify($"[Travel] LEG_FAILED id={travelId} reason=WalkSegment:{error}"); return false; }
                Log.Notify($"[Travel] WAYPOINT_REACHED id={travelId} region={rt.PlayerPosition.Region.Id} pos=({rt.PlayerPosition.X:0.0},{rt.PlayerPosition.Y:0.0})");
                continue;
            }
            if (step.Kind != "teleport" || !rt.BoolConfig("FunSro.Training.checkAllowNpcTeleports", false)) { error = "NPC teleport not explicitly enabled"; return false; }
            var link = step.Teleport;
            var budget = rt.IntConfig("FunSro.Training.NpcTeleportFeeBudget", 0);
            Log.Notify($"[Travel] TELEPORT_REQUESTED id={travelId} npc={link?.Owner?.Character?.CodeName} fee={link?.Fee} budget={(unlimitedFees ? "unlimited" : budget.ToString())}");
            if (link?.Owner?.Character == null || link.Target == null || link.Fee < 0
                || (!unlimitedFees && !FitsRemainingBudget(link.Fee, spent, budget))
                || rt.PlayerInAction || rt.HasPendingItemUse)
            { error = "NPC teleport fee/native link/action preflight blocked"; Log.Notify($"[Travel] LEG_BLOCKED id={travelId} reason=TeleportPreflight:{error}"); return false; }
            if (!CheckGold(rt, link.Fee, out error)) return false;
            if (!rt.TrySelectNpc(link, out error)) { Log.Notify($"[Travel] LEG_FAILED id={travelId} reason=SelectNpc:{error}"); return false; }
            if (!rt.Current || rt.Actor == null || rt.Actor != actor || !rt.Ready) { error = "Session changed after NPC select"; Log.Notify($"[Travel] LEG_CANCELLED id={travelId} reason=SessionChangedAfterSelect"); return false; }
            if (!CheckGold(rt, link.Fee, out error)) return false;
            long before = teleportSerial();
            if (!rt.Current || rt.PlayerInAction || rt.HasPendingItemUse || !ReserveTransition(rt.Server, before))
            { error = "Native transition busy/unresolved before submission"; Log.Notify($"[Travel] LEG_BLOCKED id={travelId} reason=TransitionBusy"); return false; }
            rt.SendTeleportPacket(link);
            var outcome = rt.AwaitTeleport(before, teleportSerial);
            Log.Notify($"[Travel] TELEPORT_RESPONSE id={travelId} completed={outcome.Completed} serialAdvanced={outcome.SerialAdvanced} ready={outcome.Ready} region={outcome.ArrivalPosition.Region.Id}");
            if (outcome.Cancelled) { error = "Stop during NPC transition; outcome may still complete, no further command"; Log.Notify($"[Travel] LEG_CANCELLED id={travelId} reason=CancelledDuringTeleport"); return false; }
            if (!outcome.Completed || outcome.Actor != actor
                || !ArrivalAccepted(rt.Current, outcome.Ready, outcome.SerialAdvanced,
                    outcome.ArrivalPosition.Region.Id, link.Target.GenRegionID,
                    outcome.ArrivalPosition.DistanceTo(link.Target.GetPosition())))
            { error = "NPC transition rejected/unknown or arrival mismatch; no retry"; Log.Notify($"[Travel] LEG_FAILED id={travelId} reason=TeleportArrivalMismatch"); return false; }
            TransitionUnresolved(rt.Server, teleportSerial());
            spent += link.Fee;
            teleportOccurred = true;
            Log.Notify($"[Travel] TELEPORT_ARRIVAL_CONFIRMED id={travelId} region={outcome.ArrivalPosition.Region.Id} pos=({outcome.ArrivalPosition.X:0.0},{outcome.ArrivalPosition.Y:0.0})");
        }
        if (rt.Current) Log.Notify($"[Travel] LEG_COMPLETE id={travelId} region={rt.PlayerPosition.Region.Id}");
        else { Log.Notify($"[Travel] LEG_CANCELLED id={travelId} reason=NotCurrent"); error = "World navigation identity/session/Stop changed"; }
        return rt.Current;
    }
    internal static bool ExecuteCore(WorldNavigationPlanner.Plan plan,IWorldTravelRuntime rt,Func<long> teleportSerial,out string error)
    {
        error=null;
        var travelId=Guid.NewGuid().ToString("N").Substring(0,8);
        if(rt.Offline){error="Offline execution blocked";Log.Notify($"[Travel] TRAVEL_BLOCKED id={travelId} reason=Offline");return false;}
        var actor=rt.Actor;
        Log.Notify($"[Travel] TRAVEL_START id={travelId} actor={actor} steps={plan.Steps.Count} fee={plan.Fee}");
        if(TransitionUnresolved(rt.Server,teleportSerial())){error="Earlier native NPC transition unresolved; no walking or duplicate request";Log.Notify($"[Travel] TRAVEL_CANCELLED id={travelId} reason=UnresolvedPriorTransition");return false;}
        long spent=0;
        var unlimitedFees = rt.BoolConfig(WorldNavigationPlanner.UnlimitedFeesKey, false);
        foreach(var step in plan.Steps)
        {
            if(!rt.Current||!rt.Ready||rt.Actor==null||rt.Actor!=actor){error="World navigation identity/session/Stop changed";Log.Notify($"[Travel] TRAVEL_CANCELLED id={travelId} reason=SessionChanged");return false;}
            if(step.Kind=="walk")
            {
                if(rt.PlayerPosition.Region.Id==step.To.Region.Id&&!rt.PlayerMoving&&rt.PlayerPosition.DistanceTo(step.To)<=1){Log.Notify($"[Travel] WALK_SEGMENT_SKIPPED id={travelId} region={step.To.Region.Id}");continue;}
                if(!rt.PrepareFootTravel(out error)){Log.Notify($"[Travel] TRAVEL_FAILED id={travelId} reason=PrepareFootTravel:{error}");return false;}
                Log.Notify($"[Travel] WALK_SEGMENT_START id={travelId} from={step.From.Region.Id} to={step.To.Region.Id}");
                if(!rt.RunWalkSegment(rt.MovementSource,step.To,out error)){Log.Notify($"[Travel] TRAVEL_FAILED id={travelId} reason=WalkSegment:{error}");return false;}
                Log.Notify($"[Travel] WAYPOINT_REACHED id={travelId} region={rt.PlayerPosition.Region.Id} pos=({rt.PlayerPosition.X:0.0},{rt.PlayerPosition.Y:0.0})");
                continue;
            }
            if(step.Kind!="teleport"||!rt.BoolConfig("FunSro.Training.checkAllowNpcTeleports",false))
            {error="NPC teleport not explicitly enabled";return false;}
            var link=step.Teleport;
            var budget = rt.IntConfig("FunSro.Training.NpcTeleportFeeBudget", 0);
            Log.Notify($"[Travel] TELEPORT_REQUESTED id={travelId} npc={link?.Owner?.Character?.CodeName} fee={link?.Fee} budget={(unlimitedFees ? "unlimited" : budget.ToString())}");
            if(link?.Owner?.Character==null||link.Target==null||link.Fee<0
                ||(!unlimitedFees&&!FitsRemainingBudget(link.Fee,spent,budget))||rt.PlayerInAction||rt.HasPendingItemUse)
            {error="NPC teleport fee/native link/action preflight blocked";Log.Notify($"[Travel] TRAVEL_BLOCKED id={travelId} reason=TeleportPreflight:{error}");return false;}
            if(!CheckGold(rt,link.Fee,out error))return false;
            if(!rt.TrySelectNpc(link,out error)){Log.Notify($"[Travel] TRAVEL_FAILED id={travelId} reason=SelectNpc:{error}");return false;}
            if(!rt.Current||rt.Actor==null||rt.Actor!=actor||!rt.Ready){error="Session changed after NPC select";Log.Notify($"[Travel] TRAVEL_CANCELLED id={travelId} reason=SessionChangedAfterSelect");return false;}
            if(!CheckGold(rt,link.Fee,out error))return false;
            long before=teleportSerial();
            if(!rt.Current||rt.PlayerInAction||rt.HasPendingItemUse||!ReserveTransition(rt.Server,before))
            {error="Native transition busy/unresolved before submission";Log.Notify($"[Travel] TRAVEL_BLOCKED id={travelId} reason=TransitionBusy");return false;}
            rt.SendTeleportPacket(link);
            var outcome=rt.AwaitTeleport(before,teleportSerial);
            Log.Notify($"[Travel] TELEPORT_RESPONSE id={travelId} completed={outcome.Completed} serialAdvanced={outcome.SerialAdvanced} ready={outcome.Ready} region={outcome.ArrivalPosition.Region.Id}");
            if(outcome.Cancelled){error="Stop during NPC transition; outcome may still complete, no further command";Log.Notify($"[Travel] TRAVEL_CANCELLED id={travelId} reason=CancelledDuringTeleport");return false;}
            if(!outcome.Completed||outcome.Actor!=actor||!ArrivalAccepted(rt.Current,outcome.Ready,outcome.SerialAdvanced,outcome.ArrivalPosition.Region.Id,link.Target.GenRegionID,outcome.ArrivalPosition.DistanceTo(link.Target.GetPosition())))
            {error="NPC transition rejected/unknown or arrival mismatch; no retry";Log.Notify($"[Travel] TRAVEL_FAILED id={travelId} reason=TeleportArrivalMismatch");return false;}
            TransitionUnresolved(rt.Server,teleportSerial());
            spent+=link.Fee;
            Log.Notify($"[Travel] TELEPORT_ARRIVAL_CONFIRMED id={travelId} region={outcome.ArrivalPosition.Region.Id} pos=({outcome.ArrivalPosition.X:0.0},{outcome.ArrivalPosition.Y:0.0})");
        }
        if(rt.Current){Log.Notify($"[Travel] TRAVEL_COMPLETE id={travelId} region={rt.PlayerPosition.Region.Id}");}else{Log.Notify($"[Travel] TRAVEL_CANCELLED id={travelId} reason=NotCurrent");error="World navigation identity/session/Stop changed";}
        return rt.Current;
    }
}

