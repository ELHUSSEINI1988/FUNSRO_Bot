using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Mathematics;

namespace FunSro.Training.Bundle.Loop;

// Native NVM topology is a planning hint, never permission to send movement.
// Every returned connector still goes through the existing local collision planner.
internal static class NativeRegionGraph
{
    internal readonly record struct Portal(ushort From, ushort To, Position Before, Position After);
    private readonly record struct Edge(ushort From, ushort To, float X1,float Y1,float X2,float Y2,byte Flags,short SourceCell,short TargetCell);
    private static readonly object Sync=new();
    private static object _archive;
    private static Dictionary<ushort,List<Portal>> _graph;
    private static Dictionary<ushort,ushort> _components;
    internal static int Regions {get;private set;}
    internal static int Links {get;private set;}
    internal static int InvalidFiles {get;private set;}
    internal static int UnmatchedEdges {get;private set;}
    private static int Count(BinaryReader r,int max)
    {int n=r.ReadInt32();if(n<0||n>max)throw new InvalidDataException("Native count outside bound");return n;}
    private static void Skip(BinaryReader r,int bytes)
    {if(bytes<0||r.BaseStream.Position+bytes>r.BaseStream.Length)throw new EndOfStreamException();r.BaseStream.Seek(bytes,SeekOrigin.Current);}
    private static List<Edge> Read(ushort region,Stream stream)
    {
        using var r=new NavMeshReader(stream);
        if(r.ReadString(12)!="JMXVNVM 1000")throw new InvalidDataException("Native NVM signature");
        int objects=r.ReadInt16();if(objects<0)throw new InvalidDataException("Native object count");
        for(int i=0;i<objects;i++) {Skip(r,30);int links=r.ReadInt16();if(links<0)throw new InvalidDataException("Native object links");Skip(r,links*6);}
        int cells=Count(r,1000000),open=Count(r,cells);
        for(int i=0;i<cells;i++){Skip(r,16);Skip(r,r.ReadByte()*2);}
        int edges=Count(r,1000000);var result=new List<Edge>();
        for(int i=0;i<edges;i++)
        {
            float x1=r.ReadSingle(),y1=r.ReadSingle(),x2=r.ReadSingle(),y2=r.ReadSingle();
            byte flags=r.ReadByte();r.ReadByte();r.ReadByte();short src=r.ReadInt16(),dst=r.ReadInt16();short from=r.ReadInt16(),to=r.ReadInt16();
            if(!float.IsFinite(x1)||!float.IsFinite(y1)||!float.IsFinite(x2)||!float.IsFinite(y2))throw new InvalidDataException("Nonfinite native edge");
            if(src>=0&&src<cells&&dst>=0&&from==region&&to>0&&(flags&3)==0)
                result.Add(new Edge(region,(ushort)to,x1,y1,x2,y2,flags,src,dst));
        }
        return result;
    }
    private static (Position A,Position B) World(Edge e)=>
        (new Position((Region)e.From,e.X1,e.Y1,0),new Position((Region)e.From,e.X2,e.Y2,0));
    private static bool Same(Edge a,Edge b)
    {
        if(a.SourceCell!=b.TargetCell||a.TargetCell!=b.SourceCell)return false;
        var x=World(a);var y=World(b);
        return (x.A.DistanceTo(y.A)<.05&&x.B.DistanceTo(y.B)<.05)||(x.A.DistanceTo(y.B)<.05&&x.B.DistanceTo(y.A)<.05);
    }
    internal static void EnsureLoaded()
    {
        lock(Sync)
        {
            if(ReferenceEquals(_archive,Game.DataPk2)&&_graph!=null)return;
            var archive=Game.DataPk2;
            if(archive==null)
            {
                // No game data loaded yet: report an empty graph instead of throwing inside recovery.
                Regions=0;Links=0;InvalidFiles=0;UnmatchedEdges=0;_graph=new();_components=new();_archive=null;return;
            }
            var edges=new Dictionary<(ushort,ushort),List<Edge>>();var regions=new HashSet<ushort>();int invalid=0,unmatched=0;
            var regionManager=NavMeshManager.RegionManager;
            for(int i=0;i<32768;i++)
            {
                ushort id=(ushort)i;
                if(regionManager==null||!regionManager.IsEnabled((RID)id)||!archive.TryGetFile($@"navmesh\nv_{id:X4}.nvm",out var file))continue;
                try
                {
                    using var stream=file.OpenRead().GetStream();var parsed=Read(id,stream);regions.Add(id);
                    foreach(var e in parsed){if(!edges.TryGetValue((e.From,e.To),out var list))edges[(e.From,e.To)]=list=new();list.Add(e);}
                }
                catch(InvalidDataException){invalid++;}catch(EndOfStreamException){invalid++;}
            }
            var graph=new Dictionary<ushort,List<Portal>>();
            foreach(var pair in edges)
            foreach(var e in pair.Value)
            {
                if(!regions.Contains(e.To)||!edges.TryGetValue((e.To,e.From),out var reverse)||!reverse.Any(other=>Same(e,other))){unmatched++;continue;}
                var w=World(e);float mx=(w.A.X+w.B.X)/2,my=(w.A.Y+w.B.Y)/2;
                var fr=(Region)e.From;var tr=(Region)e.To;
                int dx=tr.X-fr.X,dy=tr.Y-fr.Y;
                if(Math.Abs(dx)+Math.Abs(dy)!=1){unmatched++;continue;}
                // Offset derived from a reciprocal native border, not a guessed route.
                var before=new Position(mx-dx*.5f,my-dy*.5f);var after=new Position(mx+dx*.5f,my+dy*.5f);
                if(before.Region.Id!=e.From||after.Region.Id!=e.To){unmatched++;continue;}
                if(!graph.TryGetValue(e.From,out var list))graph[e.From]=list=new();
                list.Add(new Portal(e.From,e.To,before,after));
            }
            var components=new Dictionary<ushort,ushort>();
            foreach(var region in regions.OrderBy(x=>x))
            {
                if(components.ContainsKey(region))continue;
                var queue=new Queue<ushort>();queue.Enqueue(region);components[region]=region;
                while(queue.Count>0){var current=queue.Dequeue();if(!graph.TryGetValue(current,out var next))continue;
                    foreach(var edge in next)if(!components.ContainsKey(edge.To)){components[edge.To]=region;queue.Enqueue(edge.To);}}
            }
            _components=components;
            Regions=regions.Count;Links=graph.Values.Sum(x=>x.Count);InvalidFiles=invalid;UnmatchedEdges=unmatched;_archive=archive;_graph=graph;
        }
    }
    internal static ushort? Component(ushort region)
    {EnsureLoaded();return _components.TryGetValue(region,out var id)?id:null;}
    internal static string TeleportDiagnostic(ushort start,ushort goal)
    {
        var source=Component(start);var target=Component(goal);
        if(!source.HasValue||!target.HasValue)return "Native component unavailable";
        var links=Game.ReferenceManager.TeleportLinks.Where(l=>l.Owner!=null&&l.Target!=null
            &&l.Owner.GenRegionID!=0&&l.Target.GenRegionID!=0&&!((Region)l.Owner.GenRegionID).IsDungeon&&!((Region)l.Target.GenRegionID).IsDungeon).ToArray();
        var queue=new Queue<ushort>();queue.Enqueue(source.Value);var seen=new HashSet<ushort>{source.Value};
        var parents=new Dictionary<ushort,(ushort From,FunSro.Core.Client.ReferenceObjects.RefTeleportLink Link)>();
        while(queue.Count>0)
        {
            var current=queue.Dequeue();if(current==target.Value)break;
            foreach(var link in links)
            {
                if(Component(link.Owner.GenRegionID)!=current)continue;
                var next=Component(link.Target.GenRegionID);if(!next.HasValue||!seen.Add(next.Value))continue;
                parents[next.Value]=(current,link);queue.Enqueue(next.Value);
            }
        }
        if(!seen.Contains(target.Value))return $"No native TeleportLink chain from component={source} to component={target}; no teleport inferred";
        var hops=new List<string>();
        for(var current=target.Value;current!=source.Value;)
        {
            var prior=parents[current];var l=prior.Link;var at=l.Owner.GetPosition();
            hops.Add($"{l.Owner.CodeName}[id={l.OwnerTeleport},region={l.Owner.GenRegionID},x={at.X:0.###},y={at.Y:0.###},npc={l.Owner.Character?.CodeName}] -> {l.Target.CodeName}[id={l.TargetTeleport},region={l.Target.GenRegionID},fee={l.Fee},restrict={l.Restrict1}/{l.Restrict2}/{l.Restrict3}/{l.Restrict4}/{l.Restrict5}]");current=prior.From;
        }
        hops.Reverse();return "Native teleport metadata chain (NOT execution permission; local connectors and restrictions unverified): "+string.Join("; ",hops);
    }
    private static bool TryConnector(Position source,Position destination,out List<Position> route,out string error)
    {
        if(AutoRoutePathfinder.TryBuildLocal(source,destination,out route,out error,false))return true;
        // Native raycasts remain authoritative; finer sampling never creates an edge.
        return AutoRoutePathfinder.TryBuildLocal(source,destination,out route,out error,false,2f);
    }
    private sealed record SearchNode(Position Point,int Parent,List<Position> Segment,double Cost,int Depth);
    internal static bool TryBuild(Position source,Position destination,out List<Position> route,out string error)
    {
        if(TryBuildPrimary(source,destination,out route,out error))return true;
        var original=error;
        if(Component(source.Region.Id)!=Component(destination.Region.Id))return false;
        var cancellation=Kernel.OfflineMode?default:System.Threading.CancellationToken.None;
        if(!Kernel.OfflineMode&&Kernel.Bot?.TokenSource!=null)cancellation=Kernel.Bot.TokenSource.Token;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var nodes=new List<SearchNode>{new(source,-1,new(),0,0)};
        var open=new PriorityQueue<int,double>();open.Enqueue(0,source.DistanceTo(destination));
        var costs=new Dictionary<(ushort,float,float),double>{{(source.Region.Id,source.X,source.Y),0}};
        int expanded=0;
        while(open.Count>0&&expanded<2048&&watch.ElapsedMilliseconds<20000&&!cancellation.IsCancellationRequested)
        {
            var index=open.Dequeue();var current=nodes[index];expanded++;
            if(current.Depth>128)continue;
            if(current.Point.Region.Id==destination.Region.Id&&TryConnector(current.Point,destination,out var final,out _))
            {
                var segments=new List<List<Position>>{final};
                for(int n=index;n>=0;n=nodes[n].Parent)segments.Add(nodes[n].Segment);
                segments.Reverse();route=segments.SelectMany(x=>x).ToList();
                for(int k=route.Count-1;k>0;k--)if(route[k].Region.Id==route[k-1].Region.Id&&route[k].DistanceTo(route[k-1])<.01)route.RemoveAt(k);
                if(route.Count<=15000&&AutoRoutePathfinder.Validate(source,destination,route,out error))return true;
                route=null;return false;
            }
            if(!_graph.TryGetValue(current.Point.Region.Id,out var borders))continue;
            foreach(var border in borders.OrderBy(p=>current.Point.DistanceTo(p.Before)+p.After.DistanceTo(destination)).Take(48))
            {
                if(cancellation.IsCancellationRequested||watch.ElapsedMilliseconds>=20000)break;
                var key=(border.To,border.After.X,border.After.Y);
                var lower=current.Cost+current.Point.DistanceTo(border.After);
                if(costs.TryGetValue(key,out var best)&&best<=lower)continue;
                if(!AutoRoutePathfinder.TryResolveEndpoint(border.Before,"Border departure",out var before,out _)
                  ||!AutoRoutePathfinder.TryResolveEndpoint(border.After,"Border arrival",out var after,out _)
                  ||!AutoRoutePathfinder.Validate(before,after,new[]{after},out _)
                  ||!TryConnector(current.Point,before,out var segment,out _))continue;
                double distance=0;var prior=current.Point;foreach(var point in segment){distance+=prior.DistanceTo(point);prior=point;}
                distance+=before.DistanceTo(after);var cost=current.Cost+distance;
                if(costs.TryGetValue(key,out best)&&best<=cost)continue;
                costs[key]=cost;segment.Add(after);nodes.Add(new(after,index,segment,cost,current.Depth+1));
                open.Enqueue(nodes.Count-1,cost+after.DistanceTo(destination));
            }
        }
        route=null;error=original+$" Portal search stopped: expanded={expanded}; elapsedMs={watch.ElapsedMilliseconds}; cancelled={cancellation.IsCancellationRequested}; no unverified movement allowed.";return false;
    }
    private static bool TryBuildPrimary(Position source,Position destination,out List<Position> route,out string error)
    {
        route=null;
        if(!TryTrail(source.Region.Id,destination.Region.Id,out var trail,out error))return false;
        if(trail.Count>128){error="Native route exceeds safe region planning bound128";return false;}
        var primaryWatch=System.Diagnostics.Stopwatch.StartNew();
        var primaryToken=Kernel.OfflineMode?default(System.Threading.CancellationToken):Kernel.Bot?.TokenSource?.Token??default;
        var result=new List<Position>();var current=source;
        foreach(var transition in trail)
        {
            if(primaryToken.IsCancellationRequested||primaryWatch.ElapsedMilliseconds>15000){error="Native primary route planning cancelled/time-bounded";return false;}
            bool connected=false;
            // Try real reciprocal borders closest to the current verified position.
            foreach(var crossing in _graph[transition.From].Where(p=>p.To==transition.To).OrderBy(p=>p.Before.DistanceTo(current)).Take(32))
            {
                if(primaryToken.IsCancellationRequested||primaryWatch.ElapsedMilliseconds>15000)break;
                if(!AutoRoutePathfinder.TryResolveEndpoint(crossing.Before,"Portal departure",out var before,out _)
                  ||!AutoRoutePathfinder.TryResolveEndpoint(crossing.After,"Portal arrival",out var after,out _))continue;
                if(!AutoRoutePathfinder.Validate(before,after,new[]{after},out _))continue;
                if(!TryConnector(current,before,out var approach,out _))continue;
                result.AddRange(approach);result.Add(after);current=after;connected=true;break;
            }
            if(!connected){error=$"Native portal connector blocked/unresolved: {transition.From}->{transition.To}; from=({current.X:0.###},{current.Y:0.###}); candidate=({transition.Before.X:0.###},{transition.Before.Y:0.###}); no movement permitted.";return false;}
            if(result.Count>15000){error="Native route waypoint bound exceeded";return false;}
        }
        if(!TryConnector(current,destination,out var last,out var finalError))
        {error=$"Native final connector failed in region={current.Region.Id}: "+finalError;return false;}
        result.AddRange(last);
        // An identical final connector is already reached; do not queue a second
        // zero-distance move that would require a new network acknowledgement.
        for(int i=result.Count-1;i>0;i--)
            if(result[i].Region.Id==result[i-1].Region.Id && result[i].DistanceTo(result[i-1])<.01 && Math.Abs(result[i].ZOffset-result[i-1].ZOffset)<.01)
                result.RemoveAt(i);
        if(!AutoRoutePathfinder.Validate(source,destination,result,out error))return false;
        route=result;return true;
    }
    internal static bool TryTrail(ushort start,ushort goal,out List<Portal> portals,out string error)
    {
        EnsureLoaded();portals=null;error=null;
        var queue=new Queue<ushort>();var visited=new HashSet<ushort>{start};var parents=new Dictionary<ushort,Portal>();queue.Enqueue(start);
        while(queue.Count>0&&visited.Count<=32768)
        {
            var current=queue.Dequeue();if(current==goal)break;
            if(!_graph.TryGetValue(current,out var next))continue;
            foreach(var edge in next)if(visited.Add(edge.To)){parents[edge.To]=edge;queue.Enqueue(edge.To);}
        }
        if(!visited.Contains(goal)){error=$"Native region link missing: start={start}; goal={goal}; reachableRegions={visited.Count}; reciprocalLinks={Links}; no verified walking connection. "+TeleportDiagnostic(start,goal);return false;}
        portals=new();for(var id=goal;id!=start;){var edge=parents[id];portals.Add(edge);id=edge.From;}portals.Reverse();return true;
    }
}
