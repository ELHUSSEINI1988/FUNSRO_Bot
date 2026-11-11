using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Numerics;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Mathematics;

namespace InstanceProbe;
internal static class GlobalNavigationProbe
{
    public static int Run(string[] args)
    {
        ShopReferenceProbe.Run(args);Directory.CreateDirectory(args[3]);
        var assembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
        var graphType=assembly.GetType("FunSro.Training.Bundle.Loop.NavLinkGraph",true);
        var executor=assembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationExecutor",true);
        var planner=assembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationPlanner",true);int checks=0;
        void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
        object Call(Type type,string name,params object[] values)=>type.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,values);
        var path=Path.Combine(args[2],"Data/navigation_linkage.json");var graph=Call(graphType,"Load",path);
        var nodes=(IDictionary)graphType.GetField("Nodes",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(graph);
        var edges=(IList)graphType.GetField("Edges",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(graph);
        object Field(string name)=>graphType.GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(graph);
        Check(nodes.Count>4000&&edges.Count>4000,"Pinned AGPL NavLink data parsed with bounds");
        Check((int)Field("RejectedNodes")>0,"Mismatched outdoor region coordinates rejected");
        Check((int)Field("RejectedEdges")>0,"Unsupported/missing teleport metadata excluded");
        var nativeMatch=graphType.GetMethod("NativeTeleportMatches",BindingFlags.NonPublic|BindingFlags.Instance);
        int teleports=0,matches=0;
        foreach(var edge in edges){if((string)edge.GetType().GetProperty("Type").GetValue(edge)=="teleport"){teleports++;if((bool)nativeMatch.Invoke(graph,new[]{edge}))matches++;}}
        Console.WriteLine($"NAVLINK acceptedNodes={nodes.Count};acceptedEdges={edges.Count};rejectedNodes={Field("RejectedNodes")};rejectedEdges={Field("RejectedEdges")};teleports={teleports};nativeTeleportMatches={matches};SHA256={Field("Sha256")}");
        bool Arrival(bool current=true,bool ready=true,bool changed=true,ushort region=19025,ushort expected=19025,double distance=0)=>(bool)Call(executor,"ArrivalAccepted",current,ready,changed,region,expected,distance);
        Check(Arrival(),"Current expected native arrival accepted");Check(!Arrival(current:false),"Stop/session loss blocks arrival");Check(!Arrival(ready:false),"Game not Ready blocks arrival");Check(!Arrival(changed:false),"Stale Ready without transition cannot confirm teleport");Check(!Arrival(region:23687),"Wrong destination region rejected");Check(!Arrival(distance:76),"Outside native arrival range rejected");Check(!Arrival(distance:double.NaN)&&!Arrival(distance:-1),"Nonfinite/negative arrival data rejected");
        bool Fee(int fee,long spent,int budget,ulong gold)=>(bool)Call(executor,"FeeAllowed",fee,spent,budget,gold);
        Check(Fee(50000,0,50000,50000),"Exact explicit NPC budget/gold accepted");Check(!Fee(50000,0,49999,50000),"Budget shortage blocks fee");Check(!Fee(50000,0,50000,49999),"Gold shortage blocks fee");Check(!Fee(-1,0,0,0)&&!Fee(0,-1,0,0),"Invalid fee accounting blocked");Check(!Fee(1,long.MaxValue,100,100),"Overflow-shaped cumulative fee blocked");Check(Fee(0,0,0,0),"Free native gate still requires separate opt-in");
        var owner=new object();var replacement=new object();
        bool Reserve(object o,long n)=>(bool)Call(executor,"ReserveTransition",o,n);
        bool Pending(object o,long n)=>(bool)Call(executor,"TransitionUnresolved",o,n);
        Check(Reserve(owner,1),"First native transition reserved");Check(!Reserve(owner,1),"Duplicate transition blocked");Check(Pending(owner,1),"Unknown timeout/Stop remains fenced");Check(!Pending(owner,2)&&Reserve(owner,2),"Fresh native transition permits new cycle");Check(!Pending(replacement,0)&&Reserve(replacement,0),"Reconnect replaces session ownership");
        Check(!NavMeshManager.Raycast(new NavMeshTransform((RID)(ushort)23687,Vector3.Zero),new NavMeshTransform((RID)(ushort)23687,Vector3.One),NavMeshRaycastType.Move),"Unresolved ray source cell is blocked, not NullReference/free path");
        Check(!NavMeshManager.Raycast(null,new NavMeshTransform((RID)(ushort)23687,Vector3.One),NavMeshRaycastType.Move),"Null transform blocked safely");
        object[] blockedExecution={null,new Func<long>(()=>0),null};Check(!(bool)executor.GetMethod("Execute",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,blockedExecution),"Offline executor cannot send movement/NPC/Reverse");
        var corrupt=Path.Combine(args[3],"bad-license.json");File.WriteAllText(corrupt,"{\"version\":\"test\",\"license\":\"Unknown\",\"nodes\":{},\"edges\":{}}");
        bool refused=false;try{Call(graphType,"Load",corrupt);}catch(TargetInvocationException ex){refused=ex.InnerException is InvalidDataException;}
        Check(refused,"Unreviewed data license refused");
        var summary=new Dictionary<string,object>{{"nodes",nodes.Count},{"edges",edges.Count},{"rejectedNodes",Field("RejectedNodes")},{"rejectedEdges",Field("RejectedEdges")},{"nativeTeleportMatches",matches}};
        var hotanSource=args.Length>5?new Position(float.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[5],System.Globalization.CultureInfo.InvariantCulture)):new Position(116.3f,14.2f);
        foreach(var entry in new[]{("JanganToGrassland",new Position((Region)(ushort)25000,978,1307,-32),new Position(6473.1f,750.7f),false,0),("HotanToPhantom",hotanSource,new Position(-10362.5f,-3448.5f),true,50000),("PhantomLocal",new Position((Region)(ushort)18769,299,1210,0),new Position(-10362.5f,-3448.5f),false,0)})
        {
            object[] call={entry.Item2,entry.Item3,entry.Item4,entry.Item5,null,null};var watch=System.Diagnostics.Stopwatch.StartNew();
            bool ok=(bool)Call(planner,"TryPlan",call);

            var stages=new List<object>();
            if(ok)
            {
                var plan=call[4];var list=(IEnumerable)plan.GetType().GetProperty("Steps").GetValue(plan);
                foreach(var step in list){var t=step.GetType();var from=(Position)t.GetProperty("From").GetValue(step);var to=(Position)t.GetProperty("To").GetValue(step);var points=(List<Position>)t.GetProperty("Waypoints").GetValue(step);var link=(FunSro.Core.Client.ReferenceObjects.RefTeleportLink)t.GetProperty("Teleport").GetValue(step);stages.Add(new{kind=t.GetProperty("Kind").GetValue(step),planner=t.GetProperty("Planner").GetValue(step),transition=link==null?null:new{source=link.OwnerTeleport,target=link.TargetTeleport,npc=link.Owner.Character?.CodeName,sourceZone=link.Owner.ZoneName,targetZone=link.Target.ZoneName,fee=link.Fee,restrictions=new[]{link.Restrict1,link.Restrict2,link.Restrict3,link.Restrict4,link.Restrict5}},from=new{region=from.Region.Id,x=from.X,y=from.Y},to=new{region=to.Region.Id,x=to.X,y=to.Y},points=points?.Select(p=>new{region=p.Region.Id,x=p.X,y=p.Y,z=p.ZOffset}).ToArray()});}
            }
            summary[entry.Item1]=new{valid=ok,error=call[5],stages,elapsedMs=watch.ElapsedMilliseconds};
            Console.WriteLine($"GLOBAL_PLAN {entry.Item1}: valid={ok};elapsed={watch.ElapsedMilliseconds};error={call[5]}");
            if(entry.Item1=="HotanToPhantom" && !ok) { File.WriteAllText(Path.Combine(args[3],"failed-full-route.txt"),(string)call[5]); Check(false,"Release nonzero-height regression: full Hotan-to-Phantom plan must succeed: "+call[5]); }
            Check(ok||!string.IsNullOrWhiteSpace((string)call[5]),"Plan has full validated stages or named blocker: "+entry.Item1);
        }
        summary["checks"]=checks;File.WriteAllText(Path.Combine(args[3],"global-plan-results.json"),JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"GLOBAL_NAVIGATION {checks}/{checks}; synthetic safety + owned-data Offline planning, no live sends");return 0;
    }
}
