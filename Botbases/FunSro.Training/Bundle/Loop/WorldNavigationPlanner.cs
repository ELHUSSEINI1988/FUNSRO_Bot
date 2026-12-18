using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.Core.Client.ReferenceObjects;

namespace FunSro.Training.Bundle.Loop;

internal static class WorldNavigationPlanner
{
    internal const string UnlimitedFeesKey = "FunSro.Training.UnlimitedNpcTeleportFees";
    internal sealed record Step(string Kind,Position From,Position To,List<Position> Waypoints,RefTeleportLink Teleport,string Planner="NativeNavMesh");
    internal sealed record Plan(List<Step> Steps,long Fee,string DataHash);
    internal static NavLinkGraph Linkage;
    private static object _archive;
    internal static string ResolveLinkagePath(string baseDirectory)
    {
        var path=Path.Combine(baseDirectory,"Data","navigation_linkage.json");
        if(File.Exists(path))return path;
        path=Path.Combine(baseDirectory,"Data","Navigation","Silkroad-NavLink-v0.2.1","navigation_linkage.json");
        return File.Exists(path)?path:null;
    }
    internal static void LoadLinkage()
    {
        var path=ResolveLinkagePath(AppDomain.CurrentDomain.BaseDirectory);
        if(path==null){Linkage=null;_archive=Game.DataPk2;return;}
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        if(ReferenceEquals(_archive,Game.DataPk2)&&Linkage?.Sha256==hash)return;
        Linkage=NavLinkGraph.Load(path);_archive=Game.DataPk2;
    }
    internal static string LastWalkProvider;
    private static bool Walk(Position from,Position to,out List<Position> path,out string error)
    {
        error=null;
        LastWalkProvider="NativeNavMesh";
        string linkageFailure=null;
        if(Linkage!=null)
        {
            if(Linkage.TryWalk(from,to,out path,out linkageFailure)){LastWalkProvider="Oasis-Semantic-NavLink/"+Linkage.Version;return true;}
        }
        if(AutoRoutePathfinder.TryBuild(from,to,out path,out error))return true;
        if(linkageFailure!=null)error+=" NavLink: "+linkageFailure;
        return false;
    }
    internal static bool TryPlan(Position source,Position destination,bool allowTeleport,int feeBudget,out Plan plan,out string error)
        => TryPlanRemaining(source,destination,allowTeleport,feeBudget,out plan,out error,0,new());

    internal static bool TryPlanWithFeePolicy(Position source, Position destination, bool allowTeleport,
        int feeBudget, bool unlimitedFees, out Plan plan, out string error)
        => TryPlanRemaining(source, destination, allowTeleport, unlimitedFees ? null : feeBudget,
            out plan, out error, 0, new());

    /// <summary>
    ///     Plans only the first actionable leg toward <paramref name="destination"/>:
    ///     either a direct walk (if the NavMesh connects source to destination) or a
    ///     [walk-to-gate, teleport] pair for the nearest reachable NPC gate — without
    ///     computing any subsequent legs. This keeps per-call planning time short and
    ///     lets the caller dispatch movement immediately, then re-plan from the confirmed
    ///     arrival position after each gate crossing.
    /// </summary>
    internal static bool TryPlanFirstLeg(Position source, Position destination, bool allowTeleport,
        int? feeBudget, bool unlimitedFees, HashSet<(int, int)> usedGates,
        out Plan plan, out string error)
    {
        plan = null;
        if (AutoRoutePathfinder.DailyLocalRoutesOnly)
        { error = "Daily release: global navigation is not accepted. Use a validated local route, an existing walkscript, or explicitly enabled Reverse. User settings unchanged."; return false; }
        try { LoadLinkage(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or KeyNotFoundException or FormatException or OverflowException)
        { error = "NavLink data rejected: " + ex.GetType().Name; return false; }
        // Direct walk — no gate needed.
        if (Walk(source, destination, out var direct, out error))
        { plan = new(new() { new("walk", source, destination, direct, null, LastWalkProvider) }, 0, Linkage?.Sha256); return true; }
        var walkError = error;
        if (!allowTeleport) { error = walkError + " NPC teleport disabled; enable explicitly for disconnected walking components."; return false; }
        var effectiveBudget = unlimitedFees ? null : feeBudget;
        if (effectiveBudget < 0) { error = "Negative NPC teleport budget"; return false; }
        // Find the nearest gate whose approach is reachable from source, without requiring
        // that the far side also reaches destination — that is deferred to the next leg.
        var candidates = Game.ReferenceManager.TeleportLinks
            .Where(link => link.Owner?.Character != null && link.Target != null
                && link.Owner.GenRegionID != 0 && link.Target.GenRegionID != 0
                && !link.Owner.GetPosition().Region.IsDungeon && !link.Target.GetPosition().Region.IsDungeon
                && FitsFeeBudget(link.Fee, effectiveBudget)
                && !usedGates.Contains((link.OwnerTeleport, link.TargetTeleport)))
            .OrderBy(link => source.DistanceTo(link.Owner.GetApproachPosition()));
        foreach (var link in candidates.Take(32))
        {
            var approach = link.Owner.GetApproachPosition();
            // A gate away from the destination is not useful; skip gates that move further away
            // by more than the approach distance (heuristic: approach must reduce total gap).
            var arrival = link.Target.GetPosition();
            if (source.DistanceTo(approach) > 0.1 && arrival.DistanceTo(destination) >= source.DistanceTo(destination))
                continue;
            if (!Walk(source, approach, out var beforeGate, out _)) continue;
            var beforeProvider = LastWalkProvider;
            var matchedEdge = Linkage?.Edges.FirstOrDefault(e => e.Type == "teleport"
                && e.Npc == link.Owner.Character.CodeName && e.Destination == link.Target.ID
                && Linkage.NativeTeleportMatches(e));
            if (matchedEdge != null && link.Owner.Character.TeleportObjectPosition == null)
                approach = Linkage.Nodes[matchedEdge.From].Position;
            plan = new(new()
            {
                new("walk", source, approach, beforeGate, null, beforeProvider),
                new("teleport", approach, arrival, null, link),
            }, link.Fee, Linkage?.Sha256);
            error = null;
            return true;
        }
        error = walkError + " No reachable NPC gate found for first leg.";
        return false;
    }

    internal static bool FitsFeeBudget(long totalFee, int? feeBudget)
        => totalFee >= 0 && (!feeBudget.HasValue || totalFee <= feeBudget.Value);

    private static bool TryPlanRemaining(Position source,Position destination,bool allowTeleport,int? feeBudget,out Plan plan,out string error,
        int usedTransitions,HashSet<(int,int)> usedGates)
    {
        plan=null;
        if(AutoRoutePathfinder.DailyLocalRoutesOnly)
        {error="Daily release: global navigation is not accepted. Use a validated local route, an existing walkscript, or explicitly enabled Reverse. User settings unchanged.";return false;}
        try{LoadLinkage();}catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException or InvalidDataException or KeyNotFoundException or FormatException or OverflowException)
        {error="NavLink data rejected: "+ex.GetType().Name;return false;}
        if(Walk(source,destination,out var direct,out error))
        {plan=new(new(){new("walk",source,destination,direct,null,LastWalkProvider)},0,Linkage?.Sha256);return true;}
        var walkError=error;
        if(!allowTeleport){error=walkError+" NPC teleport disabled; enable explicitly for disconnected walking components.";return false;}
        if(usedTransitions>=8){error=walkError+" NPC transition limit reached";return false;}
        if(feeBudget<0){error="Negative NPC teleport budget";return false;}
        // A region component is topological, not proof that these two positions
        // can walk to one another. Native gates can bridge a local cliff inside
        // the same component. Reuse the existing walk validator and executor.
        var localBridges=Game.ReferenceManager.TeleportLinks.Where(link=>
            link.Owner?.Character!=null&&link.Target!=null&&link.Owner.GenRegionID!=0&&link.Target.GenRegionID!=0
            &&!link.Owner.GetPosition().Region.IsDungeon&&!link.Target.GetPosition().Region.IsDungeon
            &&FitsFeeBudget(link.Fee,feeBudget)&&!usedGates.Contains((link.OwnerTeleport,link.TargetTeleport)))
            .OrderBy(link=>source.DistanceTo(link.Owner.GetApproachPosition())+link.Target.GetPosition().DistanceTo(destination))
            .Take(16);
        foreach(var link in localBridges)
        {
            var approach=link.Owner.GetApproachPosition();var arrival=link.Target.GetPosition();
            if(!Walk(source,approach,out var beforeGate,out _))continue;
            var beforeProvider=LastWalkProvider;
            if(!Walk(arrival,destination,out var afterGate,out _))continue;
            plan=new(new(){new("walk",source,approach,beforeGate,null,beforeProvider),
                new("teleport",approach,arrival,null,link),
                new("walk",arrival,destination,afterGate,null,LastWalkProvider)},link.Fee,Linkage?.Sha256);
            error=null;return true;
        }
        var sourceComponent=NativeRegionGraph.Component(source.Region.Id);var targetComponent=NativeRegionGraph.Component(destination.Region.Id);
        if(sourceComponent==null||targetComponent==null){error="Native source/goal component missing";return false;}
        var excluded=new HashSet<(int,int)>(usedGates);
        for(int attempt=0;attempt<4;attempt++)
        {
            var queue=new PriorityQueue<ushort,(int Hops,double Score)>();var costs=new Dictionary<ushort,double>{{sourceComponent.Value,0}};
            var hops=new Dictionary<ushort,int>{{sourceComponent.Value,0}};
            var fees=new Dictionary<ushort,long>{{sourceComponent.Value,0}};var positions=new Dictionary<ushort,Position>{{sourceComponent.Value,source}};
            var parents=new Dictionary<ushort,(ushort From,RefTeleportLink Link)>();queue.Enqueue(sourceComponent.Value,(0,0));var closed=new HashSet<ushort>();
            while(queue.Count>0)
            {
                var current=queue.Dequeue();if(!closed.Add(current))continue;if(current==targetComponent.Value)break;
                foreach(var link in Game.ReferenceManager.TeleportLinks)
                {
                    if(link.Owner?.Character==null||link.Target==null||link.Owner.GenRegionID==0||link.Target.GenRegionID==0||link.Fee<0||excluded.Contains((link.OwnerTeleport,link.TargetTeleport)))continue;
                    if(NativeRegionGraph.Component(link.Owner.GetApproachPosition().Region.Id)!=current)continue;
                    var next=NativeRegionGraph.Component(link.Target.GenRegionID);if(next==null)continue;
                    var totalFee=fees[current]+link.Fee;if(!FitsFeeBudget(totalFee,feeBudget))continue;
                    // Prefer fewer server transitions within the explicit fee ceiling.
                    // A cheaper chain must not introduce unnecessary intermediate NPC
                    // dependencies when a direct native transition is available.
                    var value=costs[current]+positions[current].DistanceTo(link.Owner.GetApproachPosition())+link.Fee*.01;
                    var nextHops=hops[current]+1;
                    if(costs.TryGetValue(next.Value,out var old)&&(hops[next.Value]<nextHops||(hops[next.Value]==nextHops&&old<=value)))continue;
                    costs[next.Value]=value;hops[next.Value]=nextHops;fees[next.Value]=totalFee;positions[next.Value]=link.Target.GetPosition();parents[next.Value]=(current,link);queue.Enqueue(next.Value,(nextHops,value));
                }
            }
            if(!closed.Contains(targetComponent.Value)){error=walkError+(feeBudget.HasValue ? " No native teleport chain within enabled budget" : " No native teleport chain")+"; first sourceComponent="+sourceComponent+"; targetComponent="+targetComponent;return false;}
            var links=new List<RefTeleportLink>();for(var id=targetComponent.Value;id!=sourceComponent.Value;){var p=parents[id];links.Add(p.Link);id=p.From;}
            links.Reverse();if(links.Count+usedTransitions>8){error="World route exceeds8teleports";return false;}
            var steps=new List<Step>();var point=source;bool failed=false;
            foreach(var link in links)
            {
                var approach=link.Owner.GetApproachPosition();
                var matched=Linkage?.Edges.FirstOrDefault(e=>e.Type=="teleport"&&e.Npc==link.Owner.Character.CodeName&&e.Destination==link.Target.ID&&Linkage.NativeTeleportMatches(e));
                if(matched!=null&&link.Owner.Character.TeleportObjectPosition==null)approach=Linkage.Nodes[matched.From].Position;
                if(!Walk(point,approach,out var path,out error))
                {excluded.Add((link.OwnerTeleport,link.TargetTeleport));error=$"First missing approach: {link.Owner.CodeName}/{link.OwnerTeleport},NPC={link.Owner.Character.CodeName},region={approach.Region.Id},world=({approach.X},{approach.Y}): "+error;failed=true;break;}
                steps.Add(new("walk",point,approach,path,null,LastWalkProvider));var arrival=link.Target.GetPosition();
                steps.Add(new("teleport",approach,arrival,null,link));point=arrival;
            }
            if(failed)continue;
            if(!Walk(point,destination,out var final,out error))
            {
                // A native component can still contain an impassable local cliff.
                // Reuse the same validated gate planner after arrival, rather than
                // assuming that topological component equality proves a walk.
                var spent=links.Sum(x=>(long)x.Fee);
                var traversed=new HashSet<(int,int)>(usedGates);
                foreach(var link in links)traversed.Add((link.OwnerTeleport,link.TargetTeleport));
                if(links.Count>0&&FitsFeeBudget(spent,feeBudget)&&TryPlanRemaining(point,destination,true,
                    feeBudget.HasValue ? feeBudget.Value-(int)spent : null,
                    out var remainder,out var remainderError,usedTransitions+links.Count,traversed))
                {
                    steps.AddRange(remainder.Steps);
                    plan=new(steps,spent+remainder.Fee,Linkage?.Sha256);error=null;return true;
                }
                error=$"First missing arrival connector after {links.LastOrDefault()?.Target?.CodeName}: region={point.Region.Id},world=({point.X},{point.Y})->{destination.Region.Id}({destination.X},{destination.Y}): "+error;
                return false;
            }
            steps.Add(new("walk",point,destination,final,null,LastWalkProvider));plan=new(steps,links.Sum(x=>(long)x.Fee),Linkage?.Sha256);return true;
        }
        error="Verified global connectors unavailable; "+error;return false;
    }
}


