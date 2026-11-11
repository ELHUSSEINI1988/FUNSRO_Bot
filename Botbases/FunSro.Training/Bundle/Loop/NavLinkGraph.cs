using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Security.Cryptography;
using FunSro.Core;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Loop;

// Original adapter for AGPL-3.0 Silkroad-NavLink data. External edges are hints,
// not movement commands; all walks must pass the owned client's collision planner.
internal sealed class NavLinkGraph
{
    // OasisBot NavigationManager.GetSemanticName/CalculatePathToTrainingArea:
    // merge raw IDs describing the same metre/region before building adjacency.
    // AGPL-3.0 source attribution: see Dependencies/Navigation/OasisBot-PROVENANCE.md.
    internal static string SemanticName(Position p)=>$"{(int)Math.Floor(p.X)}_{(int)Math.Floor(p.Y)}_{p.Region.Id}";
    internal sealed record Node(string Id,Position Position);
    internal sealed record Edge(string From,string To,string Type,string Npc,uint Destination);
    internal readonly Dictionary<string,Node> Nodes=new();
    internal readonly List<Edge> Edges=new();
    internal int RejectedNodes,RejectedEdges;
    internal string Version,License,Sha256;
    internal static NavLinkGraph Load(string path)
    {
        var bytes=File.ReadAllBytes(path);if(bytes.Length>8000000)throw new InvalidDataException("NavLink file exceeds8MB");
        using var json=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});var root=json.RootElement;
        var graph=new NavLinkGraph{Version=root.GetProperty("version").GetString(),License=root.GetProperty("license").GetString(),Sha256=Convert.ToHexString(SHA256.HashData(bytes))};
        if(graph.License is not ("AGPLv3" or "AGPL-3.0" or "AGPL-3.0-only"))throw new InvalidDataException("Unreviewed NavLink license");
        var nodes=root.GetProperty("nodes");var edges=root.GetProperty("edges");
        if(nodes.GetRawText().Length>7000000)throw new InvalidDataException("NavLink nodes too large");
        foreach(var entry in nodes.EnumerateObject())
        {
            if(graph.Nodes.Count>=20000)throw new InvalidDataException("NavLink node bound");
            float x=entry.Value.GetProperty("x").GetSingle(),y=entry.Value.GetProperty("y").GetSingle();ushort region=entry.Value.GetProperty("region").GetUInt16();
            if(!float.IsFinite(x)||!float.IsFinite(y)){graph.RejectedNodes++;continue;}
            var point=new Position(x,y);
            if(entry.Name.Length>128||region==0||region>=32768||point.Region.Id!=region){graph.RejectedNodes++;continue;}
            graph.Nodes.Add(entry.Name,new(entry.Name,point));
        }
        foreach(var entry in edges.EnumerateObject())
        {
            if(graph.Edges.Count>=50000)throw new InvalidDataException("NavLink edge bound");
            var value=entry.Value;var from=value.GetProperty("from").GetString();var to=value.GetProperty("to").GetString();var type=value.GetProperty("type").GetString();
            string npc=value.TryGetProperty("npc",out var n)?n.GetString():null;uint dest=value.TryGetProperty("dest",out var d)&&d.TryGetUInt32(out var id)?id:0;
            if(!graph.Nodes.ContainsKey(from)||!graph.Nodes.ContainsKey(to)||type is not ("walk" or "teleport")||(type=="teleport"&&(string.IsNullOrWhiteSpace(npc)||dest==0))){graph.RejectedEdges++;continue;}
            graph.Edges.Add(new(from,to,type,npc,dest));
        }
        return graph;
    }
    internal bool NativeTeleportMatches(Edge edge)
    {
        if(edge.Type!="teleport")return false;
        return Game.ReferenceManager.TeleportLinks.Any(link=>link.Owner?.Character?.CodeName==edge.Npc && link.Target?.ID==edge.Destination
            && Nodes[edge.From].Position.Region.Id==link.Owner.GenRegionID && Nodes[edge.To].Position.Region.Id==link.Target.GenRegionID
            && Nodes[edge.From].Position.DistanceTo(link.Owner.GetPosition())<=100&&Nodes[edge.To].Position.DistanceTo(link.Target.GetPosition())<=100);
    }
    internal bool TryWalk(Position source,Position destination,out List<Position> route,out string error)
    {
        route=null;error=null;
        if(!AutoRoutePathfinder.TryResolveEndpoint(source,"Oasis route start",out source,out error)
          ||!AutoRoutePathfinder.TryResolveEndpoint(destination,"Oasis route goal",out destination,out error))return false;
        var canonical=Nodes.Values.GroupBy(n=>SemanticName(n.Position)).ToDictionary(g=>g.Key,g=>g.First());
        var aliases=Nodes.Values.ToDictionary(n=>n.Id,n=>canonical[SemanticName(n.Position)].Id);
        // Oasis's endpoint coverage rule is <1000m. Every connector still has to
        // pass native collision validation; expanding coverage never grants a jump.
        var starts=canonical.Values.Where(n=>n.Position.DistanceTo(source)<1000).OrderBy(n=>n.Position.DistanceTo(source)).Take(1).ToArray();
        var goals=canonical.Values.Where(n=>n.Position.DistanceTo(destination)<1000).OrderBy(n=>n.Position.DistanceTo(destination)).Take(1).ToArray();
        if(starts.Length==0||goals.Length==0){error=$"Oasis NavLink endpoint gap >=1000m: startCandidates={starts.Length},goalCandidates={goals.Length}; no invented connector.";return false;}
        var adjacency=canonical.Values.ToDictionary(n=>n.Id,n=>new List<string>());
        foreach(var edge in Edges.Where(e=>e.Type=="walk"))
        {var from=aliases[edge.From];var to=aliases[edge.To];if(from==to)continue;adjacency[from].Add(to);adjacency[to].Add(from);}
        var blocked=new HashSet<(string,string)>();var watch=System.Diagnostics.Stopwatch.StartNew();
        var cancellation=Kernel.OfflineMode?default(System.Threading.CancellationToken):Kernel.Bot?.TokenSource?.Token??default;
        for(int attempt=0;attempt<16&&watch.ElapsedMilliseconds<20000&&!cancellation.IsCancellationRequested;attempt++)
        {
            var queue=new PriorityQueue<string,double>();var cost=new Dictionary<string,double>();var parent=new Dictionary<string,string>();
            foreach(var start in starts){cost[start.Id]=source.DistanceTo(start.Position);queue.Enqueue(start.Id,cost[start.Id]);}
            string goal=null;var closed=new HashSet<string>();
            while(queue.Count>0&&!cancellation.IsCancellationRequested)
            {
                var current=queue.Dequeue();if(!closed.Add(current))continue;
                if(goals.Any(n=>n.Id==current)){goal=current;break;}
                foreach(var next in adjacency[current])
                {
                    if(blocked.Contains((current,next)))continue;
                    double value=cost[current]+Nodes[current].Position.DistanceTo(Nodes[next].Position);
                    if(cost.TryGetValue(next,out var old)&&old<=value)continue;cost[next]=value;parent[next]=current;queue.Enqueue(next,value);
                }
            }
            if(goal==null){error="NavLink walking graph disconnected after rejected connectors.";return false;}
            var keys=new List<string>{goal};while(parent.TryGetValue(keys[^1],out var previous))keys.Add(previous);keys.Reverse();
            var points=new List<Position>();var currentPoint=source;bool valid=true;string priorKey=null;
            foreach(var key in keys)
            {
                if(cancellation.IsCancellationRequested){error="NavLink planning cancelled";return false;}
                if(!AutoRoutePathfinder.TryBuildLocal(currentPoint,Nodes[key].Position,out var part,out error,true))
                {if(priorKey==null){starts=starts.Where(n=>n.Id!=key).ToArray();}else blocked.Add((priorKey,key));valid=false;break;}
                points.AddRange(part);currentPoint=part[^1];priorKey=key;
            }
            if(!valid)continue;
            if(!AutoRoutePathfinder.TryBuildLocal(currentPoint,destination,out var final,out error,true))return false;
            points.AddRange(final);if(AutoRoutePathfinder.Validate(source,destination,points,out error)){route=points;return true;}
        }
        error="NavLink planning bound/cancellation reached; last="+error;return false;
    }
}
