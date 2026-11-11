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
        =>fee>=0&&spent>=0&&budget>=0&&spent<=(long)budget-fee&&gold>=(ulong)fee;
    private static bool PrepareFootTravel(Player player,Func<bool> current,out string error,int timeoutMs=5000)
    {
        error=null;
        var deadline=Environment.TickCount64+Math.Clamp(timeoutMs,1,5000);
        while(current()&&player.Movement.Moving&&Environment.TickCount64<deadline)Thread.Sleep(10);
        if(!current()||player.Movement.Moving){error="Existing movement/Stop unresolved before strict walking; no command sent";return false;}
        var vehicle=player.Vehicle;
        if(vehicle==null)return true;
        Log.Notify($"[WorldNav] Strict route requires walking; native dismount submitted once: UID={vehicle.UniqueId}");
        vehicle.Dismount();
        deadline=Environment.TickCount64+Math.Clamp(timeoutMs,1,5000);
        while(current()&&player.HasActiveVehicle&&Environment.TickCount64<deadline)Thread.Sleep(10);
        if(!current()||player.HasActiveVehicle){error="Native dismount not confirmed or Stop; no walk or retry sent";return false;}
        return true;
    }
    internal static bool ArrivalAccepted(bool current,bool ready,bool changed,ushort region,ushort expected,double distance)
        =>current&&ready&&changed&&region==expected&&double.IsFinite(distance)&&distance>=0&&distance<=75;
    internal static bool Execute(WorldNavigationPlanner.Plan plan,Func<long> teleportSerial,out string error)
    {
        error=null;if(Kernel.OfflineMode){error="Offline execution blocked";return false;}
        var proxy=Kernel.Proxy;var server=proxy?.Server;var actor=Game.Player?.Name;var profile=ProfileManager.SelectedProfile;
        var token=Kernel.Bot?.TokenSource?.Token??new CancellationToken(true);
        bool Current()=>!token.IsCancellationRequested&&Kernel.Bot?.Running==true&&ReferenceEquals(proxy,Kernel.Proxy)&&ReferenceEquals(server,Kernel.Proxy?.Server)&&server?.IsConnected==true&&profile==ProfileManager.SelectedProfile;
        if(TransitionUnresolved(server,teleportSerial())){error="Earlier native NPC transition unresolved; no walking or duplicate request";return false;}
        long spent=0;
        foreach(var step in plan.Steps)
        {
            if(!Current()||!Game.Ready||Game.Player?.Name!=actor){error="World navigation identity/session/Stop changed";return false;}
            if(step.Kind=="walk")
            {
                if(Game.Player.Position.Region.Id==step.To.Region.Id&&!Game.Player.Movement.Moving&&Game.Player.Position.DistanceTo(step.To)<=1)continue;
                if(!PrepareFootTravel(Game.Player,()=>Current()&&Game.Ready&&Game.Player?.Name==actor,out error))return false;
                // Re-plan from actual post-teleport position; never replay a stale connector.
                if(!WorldNavigationPlanner.TryPlan(Game.Player.Movement.Source,step.To,false,0,out var fresh,out error))return false;
                foreach(var part in fresh.Steps)
                {
                    if(part.Kind!="walk"||!Current()){error="Unexpected walk stage";return false;}
                    ScriptManager.Load(part.Waypoints.ConvertAll(AutoRoutePathfinder.ToMoveCommand).ToArray());
                    ScriptManager.RunScript(false,false,true);
                    if(!Current()||!ScriptManager.LastRunSucceeded){error="World walking cancelled/failed; no automatic retry";return false;}
                }
                continue;
            }
            if(step.Kind!="teleport"||!PlayerConfig.Get("FunSro.Training.checkAllowNpcTeleports",false))
            {error="NPC teleport not explicitly enabled";return false;}
            var link=step.Teleport;
            if(link?.Owner?.Character==null||link.Target==null||!FeeAllowed(link.Fee,spent,PlayerConfig.Get("FunSro.Training.NpcTeleportFeeBudget",0),Game.Player.Gold)||Game.Player.InAction||ItemUseEvidence.HasPending(server))
            {error="NPC teleport fee/native link/action preflight blocked";return false;}
            if(!SpawnManager.TryGetEntity<SpawnedBionic>(p=>p.Id==link.Owner.AssocRefObjId&&p.Record.CodeName==link.Owner.Character.CodeName,out var npc))
            {error=$"Native NPC not in current spawn state: {link.Owner.Character.CodeName}; region={Game.Player.Position.Region.Id}; actual=({Game.Player.Position.X},{Game.Player.Position.Y}); no teleport request sent";return false;}
            if(!npc.TrySelect())
            {error=$"Native NPC selection not confirmed: {link.Owner.Character.CodeName}; UID={npc.UniqueId}; distance={npc.DistanceToPlayer:0.###}; no teleport request sent";return false;}
            if(!Current()||Game.Player?.Name!=actor||!Game.Ready){error="Session changed after NPC select";return false;}
            long before=teleportSerial();
            var packet=new Packet(0x705A);packet.WriteUInt(npc.UniqueId);packet.WriteByte(2);packet.WriteUInt(link.Target.ID);
            var callback=new AwaitCallback(null,(ushort)(Game.ClientType==GameClientType.Rigid?0x3077:0x3012));
            if(!Current()||Game.Player.InAction||ItemUseEvidence.HasPending(server)||!ReserveTransition(server,before))
            {error="Native transition busy/unresolved before submission";return false;}
            Log.Notify($"[WorldNav] NPC transition submitted once: {link.Owner.CodeName}/{link.OwnerTeleport}->{link.Target.CodeName}/{link.TargetTeleport}; runtimeUID={npc.UniqueId}; refObject={npc.Id}; fee={link.Fee}; native restrictions remain server-authoritative");
            PacketManager.SendPacket(packet,PacketDestination.Server,callback);
            try{callback.AwaitResponseAsync(60000,token).GetAwaiter().GetResult();}catch(OperationCanceledException){error="Stop during NPC transition; outcome may still complete, no further command";return false;}
            var deadline=Environment.TickCount64+10000;
            while(Current()&&Environment.TickCount64<deadline&&(!Game.Ready||teleportSerial()<=before))Thread.Sleep(50);
            var player=Game.Player;
            if(!callback.IsCompleted||player==null||player.Name!=actor||!ArrivalAccepted(Current(),Game.Ready,teleportSerial()>before,player.Position.Region.Id,link.Target.GenRegionID,player.Position.DistanceTo(link.Target.GetPosition())))
            {error="NPC transition rejected/unknown or arrival mismatch; no retry";return false;}
            TransitionUnresolved(server,teleportSerial());
            spent+=link.Fee;
            Log.Notify($"[WorldNav] Native transition confirmed: region={player.Position.Region.Id}; actual=({player.Position.X},{player.Position.Y}); Ready=true");
        }
        return Current();
    }
}

