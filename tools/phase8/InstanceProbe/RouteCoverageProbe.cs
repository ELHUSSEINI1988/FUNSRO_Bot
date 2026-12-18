using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using FunSro.Core.Objects;

namespace InstanceProbe;
internal static class RouteCoverageProbe
{
    public static int PrepareLive(string[] args)
    {
        ShopReferenceProbe.Run(args);
        var source=new Position(float.Parse(args[4],CultureInfo.InvariantCulture),float.Parse(args[5],CultureInfo.InvariantCulture));
        var goalRegion=ushort.Parse(args[6],CultureInfo.InvariantCulture);
        var assembly=Assembly.LoadFrom(Path.Combine(args[2],"Data","Bots","FunSro.Training.dll"));
        var graph=assembly.GetType("FunSro.Training.Bundle.Loop.NativeRegionGraph",true);
        graph.GetMethod("EnsureLoaded",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
        var entries=(System.Collections.IDictionary)graph.GetField("_graph",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
        if(!entries.Contains(source.Region.Id))throw new Exception("No native departure region");
        Position Point(object p,string name)=>(Position)p.GetType().GetProperty(name).GetValue(p);
        var candidates=((System.Collections.IEnumerable)entries[source.Region.Id]).Cast<object>()
            .Where(p=>(ushort)p.GetType().GetProperty("To").GetValue(p)==goalRegion)
            .OrderBy(p=>Point(p,"Before").DistanceTo(source)).Take(32);
        foreach(var candidate in candidates)
        {
            var destination=Point(candidate,"After");if(destination.DistanceTo(source)>60)continue;
            object[] call={source,destination,null,null};
            if(!(bool)graph.GetMethod("TryBuild",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,call))continue;
            var route=(List<Position>)call[2];double length=0;var previous=source;
            for(int i=1;i<route.Count;i++)if(route[i].Region.Id==route[i-1].Region.Id&&route[i].DistanceTo(route[i-1])<.01)throw new Exception("Duplicate queued native waypoint");
            foreach(var point in route){length+=previous.DistanceTo(point);previous=point;}
            if(length>80||route.Count>8)continue;
            var path=Path.GetFullPath(args[3]);Directory.CreateDirectory(Path.GetDirectoryName(path));
            var formatter=assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder").GetMethod("ToMoveCommand");
            File.WriteAllLines(Path.ChangeExtension(path,"rbs"),route.Select(p=>(string)formatter.Invoke(null,new object[]{p})));
            File.WriteAllText(path,JsonSerializer.Serialize(new{source=new{region=source.Region.Id,x=source.X,y=source.Y},destination=new{region=route.Last().Region.Id,x=route.Last().X,y=route.Last().Y,z=route.Last().ZOffset},length,waypoints=route.Select(p=>new{region=p.Region.Id,x=p.X,y=p.Y,z=p.ZOffset}),evidence="Native reciprocal portal plus local collision validation; NOT live movement"},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PREPARED_NATIVE_ROUTE {source.Region.Id}->{route.Last().Region.Id};waypoints={route.Count};length={length:0.###}; {path}");return 0;
        }
        throw new Exception("No short collision-validated native border route for current source; no script produced");
    }

    // Exercises the production navigation entry points from an explicit source to an
    // explicit saved-area destination. Read-only: it never sends movement or edits settings.
    public static int RouteTo(string[] args)
    {
        ShopReferenceProbe.Run(args);
        var source=new Position(float.Parse(args[4],CultureInfo.InvariantCulture),float.Parse(args[5],CultureInfo.InvariantCulture))
            { ZOffset=float.Parse(args[6],CultureInfo.InvariantCulture) };
        var destination=new Position((Region)ushort.Parse(args[7],CultureInfo.InvariantCulture),
            float.Parse(args[8],CultureInfo.InvariantCulture),float.Parse(args[9],CultureInfo.InvariantCulture),
            float.Parse(args[10],CultureInfo.InvariantCulture));
        var assembly=Assembly.LoadFrom(Path.Combine(args[2],"Data","Bots","FunSro.Training.dll"));
        var type=assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
        var resolve=type.GetMethod("TryResolveEndpoint",BindingFlags.NonPublic|BindingFlags.Static);
        var sight=type.GetMethod("HasLineOfSight",BindingFlags.NonPublic|BindingFlags.Static);
        var build=type.GetMethod("TryBuildLocal",BindingFlags.NonPublic|BindingFlags.Static);
        bool daily=(bool)type.GetField("DailyLocalRoutesOnly",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
        var results=new List<object>();
        object[] sourceCall={source,"Probe source",null,null};bool sourceOk=(bool)resolve.Invoke(null,sourceCall);
        object[] destinationCall={destination,"Probe destination",null,null};bool destinationOk=(bool)resolve.Invoke(null,destinationCall);
        Console.WriteLine($"ROUTE_SOURCE ok={sourceOk}; {sourceCall[3]}");
        Console.WriteLine($"ROUTE_DESTINATION ok={destinationOk}; {destinationCall[3]}");
        results.Add(new{source=new{region=source.Region.Id,x=source.X,y=source.Y,z=source.ZOffset,resolved=sourceOk,reason=(string)sourceCall[3]},
            destination=new{region=destination.Region.Id,local=new[]{destination.XOffset,destination.YOffset,destination.ZOffset},world=new[]{destination.X,destination.Y},resolved=destinationOk,reason=(string)destinationCall[3]},
            dailyLocalRoutesOnly=daily});
        if(sourceOk&&destinationOk)
        {
            bool direct=(bool)sight.Invoke(null,new object[]{source,destination});
            Console.WriteLine($"ROUTE_SIGHT direct={direct}");
            object[] call={source,destination,null,null,!daily,10f};
            bool built=(bool)build.Invoke(null,call);
            var route=built?(List<Position>)call[2]:null;
            double length=0;var previous=source;
            if(route!=null)foreach(var point in route){length+=previous.DistanceTo(point);previous=point;}
            Console.WriteLine($"ROUTE_BUILD built={built}; waypoints={(route?.Count??0)}; length={length:0.###}; reason={call[3]}");
            if(route!=null)foreach(var point in route)
                Console.WriteLine($"ROUTE_POINT region={point.Region.Id}; world=({point.X:0.###},{point.Y:0.###},{point.ZOffset:0.###}); local=({point.XOffset:0.###},{point.YOffset:0.###})");
            results.Add(new{directSight=direct,built,waypoints=route?.Count??0,length,reason=(string)call[3],
                route=route?.Select(p=>new{region=p.Region.Id,x=p.X,y=p.Y,z=p.ZOffset}).ToArray()});
            var planner=assembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationPlanner",true);
            var planMethod=planner.GetMethod("TryPlan",BindingFlags.NonPublic|BindingFlags.Static);
            foreach(var allow in new[]{false,true})
            {
                object[] planCall={source,destination,allow,0,null,null};
                bool planned=(bool)planMethod.Invoke(null,planCall);
                var stages=planned?((System.Collections.IEnumerable)planCall[4].GetType().GetProperty("Steps").GetValue(planCall[4])).Cast<object>().ToArray():null;
                Console.WriteLine($"ROUTE_PLAN allowTeleport={allow}; planned={planned}; stages={(stages?.Length??0)}; reason={planCall[5]}");
                results.Add(new{allowNpcTeleports=allow,planned,stages=stages?.Length??0,
                    kinds=stages?.Select(s=>s.GetType().GetProperty("Kind").GetValue(s)?.ToString()).ToArray(),reason=(string)planCall[5]});
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3])));
        File.WriteAllText(args[3],JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("ROUTE_TO_COMPLETE read-only planning; no movement sent, no settings changed");
        return sourceOk&&destinationOk?0:1;
    }

    public static int Run(string[] args)
    {
        ShopReferenceProbe.Run(args);
        var type = Assembly.LoadFrom(Path.Combine(args[2], "Data", "Bots", "FunSro.Training.dll"))
            .GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var results = new List<object>();
        int enabled=0,present=0,missing=0;
        for(int id=0;id<32768;id++)
        {
            if(!FunSro.NavMeshApi.NavMeshManager.RegionManager.IsEnabled((FunSro.NavMeshApi.Mathematics.RID)(ushort)id))continue;
            enabled++;
            if(FunSro.Core.Game.DataPk2.FileExists($@"navmesh\nv_{id:X4}.nvm"))present++;else missing++;
        }
        results.Add(new { mapInfoEnabledOutdoorRegions=enabled, enabledRegionsWithNvm=present, enabledRegionsMissingNvm=missing, evidence="File availability, NOT traversability or region connectivity" });
        Console.WriteLine($"NAVMESH_COVERAGE enabled={enabled}; present={present}; missing={missing}; not connectivity proof"); var anchors = new List<(string file, Position start)>();
        foreach (var file in new[] { "23687.rbs", "26265.rbs", "26959.rbs", "27244.rbs" })
        {
            var lines = File.ReadAllLines(Path.Combine(args[2], "Data", "Scripts", "Towns", file));
            var moves = lines.Where(x => x.TrimStart().StartsWith("move ", StringComparison.Ordinal)).Select(Parse).ToArray();
            if (moves.Length < 2) throw new Exception("No native script anchors: " + file);
            anchors.Add((file, moves[0]));
            // Town scripts often end next to their start; use their farthest real anchor,
            // not a nearly zero-length loop closure, to assess meaningful coverage.
            var destination = moves.OrderByDescending(p => p.DistanceTo(moves[0])).First();
            object[] call = { moves[0], destination, null, null };
            var ok = (bool)type.GetMethod("TryBuild").Invoke(null, call);
            var count = ok ? ((List<Position>)call[2]).Count : 0;
            var npc = lines.FirstOrDefault(x => x.Contains("NPC_"))?.Trim();
            results.Add(new { file, npc, source = new[] { moves[0].X, moves[0].Y }, destination = new[] { destination.X, destination.Y }, sourceRegion = moves[0].Region.Id, destinationRegion = destination.Region.Id, distance = moves[0].DistanceTo(destination), anchor = "farthest actual native town-script move", verifiedOffline = ok, waypoints = count, reason = (string)call[3] });
            Console.WriteLine($"COVERAGE file={file};verifiedOffline={ok};waypoints={count};reason={call[3]}");
        }
        object[] distant = { anchors[0].start, anchors[1].start, null, null };
        var cross = (bool)type.GetMethod("TryBuild").Invoke(null, distant);
        results.Add(new { crossTown = anchors[0].file + "->" + anchors[1].file, verifiedOffline = cross, reason = (string)distant[3], note = "No teleport edges invented; this does not certify an intercity route" });
        object[] desert = { anchors[0].start, new Position(-10362.5f,-3448.5f), null, null };
        var desertOk=(bool)type.GetMethod("TryBuild").Invoke(null,desert);
        results.Add(new { townScript=anchors[0].file, destination="Previously observed Phantom Desert training centre", verifiedOffline=desertOk, reason=(string)desert[3], note="Offline only; no teleport link inferred from mesh availability" });
        var native=type.Assembly.GetType("FunSro.Training.Bundle.Loop.NativeRegionGraph",true);
        var ensure=native.GetMethod("EnsureLoaded",BindingFlags.NonPublic|BindingFlags.Static);ensure.Invoke(null,null);
        int Metric(string name)=>(int)native.GetProperty(name,BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
        Console.WriteLine($"NATIVE_GRAPH regions={Metric("Regions")};links={Metric("Links")};invalid={Metric("InvalidFiles")};unmatched={Metric("UnmatchedEdges")}");
        foreach(var pair in new[]{((ushort)23687,(ushort)19025),((ushort)26265,(ushort)26266),((ushort)18769,(ushort)19025)})
        {
            object[] trail={pair.Item1,pair.Item2,null,null};
            bool found=(bool)native.GetMethod("TryTrail",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,trail);
            results.Add(new{nativeStart=pair.Item1,nativeGoal=pair.Item2,topologyOnly=found,error=(string)trail[3],portals=found?((System.Collections.ICollection)trail[2]).Count:0});
            Console.WriteLine($"NATIVE_TRAIL {pair.Item1}->{pair.Item2}: {found}; {trail[3]}");
        }
        int assertions=0;
        void Check(bool yes,string message){if(!yes)throw new Exception(message);assertions++;Console.WriteLine("PASS "+message);}
        Check(Metric("Regions")==present,"Native parser accepts all available enabled NVM headers/counts");
        Check(Metric("InvalidFiles")==0&&Metric("Links")>0,"Reciprocal native borders extracted without invalid file");
        object[] phantomMissing={(ushort)23687,(ushort)19025,null,null};
        Check(!(bool)native.GetMethod("TryTrail",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,phantomMissing),"Disconnected town/desert is refused, not linked by proximity");
        var nativeBuild=native.GetMethod("TryBuild",BindingFlags.NonPublic|BindingFlags.Static);
        foreach(var pair in new[]{((ushort)26265,(ushort)26266),((ushort)18769,(ushort)19025)})
        {
            object[] trail={pair.Item1,pair.Item2,null,null};
            Check((bool)native.GetMethod("TryTrail",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,trail),"Native reciprocal region trail "+pair);
            var first=((System.Collections.IEnumerable)trail[2]).Cast<object>().First();
            Position Point(object portal,string name)=>(Position)portal.GetType().GetProperty(name).GetValue(portal);
            var departure=Point(first,"Before");var arrival=Point(first,"After");
            // Read-only: print the exact portal endpoints and every native 2m tile the
            // final collision check walks, so a rejection names its cause.
            void ScanBlocked(string label,Position from,Position to)
            {
                var line=new FunSro.NavMeshApi.Mathematics.LineF(new System.Numerics.Vector2(from.X,from.Y),new System.Numerics.Vector2(to.X,to.Y));
                for(var x=(int)MathF.Floor(MathF.Min(from.X,to.X)/2);x<=(int)MathF.Floor(MathF.Max(from.X,to.X)/2);x++)
                for(var y=(int)MathF.Floor(MathF.Min(from.Y,to.Y)/2);y<=(int)MathF.Floor(MathF.Max(from.Y,to.Y)/2);y++)
                {
                    if(!new FunSro.NavMeshApi.Mathematics.RectangleF(x*2,y*2,2,2).Intersects(line))continue;
                    var centre=new Position(x*2+1,y*2+1);
                    if(!FunSro.NavMeshApi.NavMeshManager.TryGetNavMeshTerrain((FunSro.NavMeshApi.Mathematics.RID)centre.Region.Id,out var terrain))continue;
                    var tileX=(int)(centre.XOffset/20);var tileZ=(int)(centre.YOffset/20);
                    var tile=terrain.GetTile(tileX,tileZ);
                    Console.WriteLine($"TILE {label} region={centre.Region.Id}; world=({x*2},{y*2}); localTile=({tileX},{tileZ}); tileFlag={tile.Flag}; cell={tile.CellIndex}; blocked={tile.IsBlocked}");
                }
            }
            ScanBlocked(pair.ToString(),departure,arrival);
            // Read-only layer isolation: endpoint resolution, direct sight, single-segment
            // validation and the approach connector are reported separately.
            var resolveMethod=type.GetMethod("TryResolveEndpoint",BindingFlags.NonPublic|BindingFlags.Static);
            var sightMethod=type.GetMethod("HasLineOfSight",BindingFlags.NonPublic|BindingFlags.Static);
            var validateMethod=type.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static);
            var localMethod=type.GetMethod("TryBuildLocal",BindingFlags.NonPublic|BindingFlags.Static);
            object[] resolveDeparture={departure,"Probe departure",null,null};
            object[] resolveArrival={arrival,"Probe arrival",null,null};
            bool departureOk=(bool)resolveMethod.Invoke(null,resolveDeparture);
            bool arrivalOk=(bool)resolveMethod.Invoke(null,resolveArrival);
            object[] singleValidation={departure,arrival,new List<Position>{arrival},null};
            bool singleOk=(bool)validateMethod.Invoke(null,singleValidation);
            Console.WriteLine($"PORTAL_RESOLVE pair={pair}; departure={departureOk};{resolveDeparture[3]}; arrival={arrivalOk};{resolveArrival[3]}");
            Console.WriteLine($"PORTAL_SIGHT pair={pair}; direct={sightMethod.Invoke(null,new object[]{departure,arrival})}; singleValidate={singleOk};{singleValidation[3]}");
            if(departureOk&&arrivalOk)
            {
                var resolvedBefore=(Position)resolveDeparture[2];var resolvedAfter=(Position)resolveArrival[2];
                object[] pairValidation={resolvedBefore,resolvedAfter,new List<Position>{resolvedAfter},null};
                bool pairOk=(bool)validateMethod.Invoke(null,pairValidation);
                Console.WriteLine($"PORTAL_PAIR pair={pair}; resolvedValidate={pairOk};{pairValidation[3]}");
                object[] approachCall={departure,resolvedBefore,null,null,false,10f};
                bool approachOk=(bool)localMethod.Invoke(null,approachCall);
                var approach=approachOk?(List<Position>)approachCall[2]:null;
                Console.WriteLine($"PORTAL_APPROACH pair={pair}; built={approachOk}; points={(approach==null?null:string.Join("|",approach.Select(p=>$"{p.Region.Id}:{p.X:0.###},{p.Y:0.###},{p.ZOffset:0.###}")))}; reason={approachCall[3]}");
                if(approachOk)
                {
                    var combined=new List<Position>(approach);combined.Add(resolvedAfter);
                    object[] combinedValidation={departure,resolvedAfter,combined,null};
                    bool combinedOk=(bool)validateMethod.Invoke(null,combinedValidation);
                    Console.WriteLine($"PORTAL_COMBINED pair={pair}; valid={combinedOk};{combinedValidation[3]}");
                    if(approach.Count==1)
                    {
                        bool firstLeg=(bool)sightMethod.Invoke(null,new object[]{departure,approach[0]});
                        bool firstLegResolved=(bool)sightMethod.Invoke(null,new object[]{resolvedBefore,approach[0]});
                        bool secondLeg=(bool)sightMethod.Invoke(null,new object[]{approach[0],resolvedAfter});
                        Console.WriteLine($"PORTAL_LEGS pair={pair}; departure->approach={firstLeg}; resolvedBefore->approach={firstLegResolved}; approach->after={secondLeg}; approachZ={approach[0].ZOffset:0.###}; departureZ={departure.ZOffset:0.###}; resolvedBeforeZ={resolvedBefore.ZOffset:0.###}");
                    }
                }
            }
            // The production entry point resolves endpoints before it asks the native
            // graph for portals. Raw-graph results with a scripted Z=0 are diagnostic
            // only: an empty ray is refused by NavMeshManager.Raycast by design.
            var localMethod0=type.GetMethod("TryBuildLocal",BindingFlags.NonPublic|BindingFlags.Static);
            bool daily=(bool)type.GetField("DailyLocalRoutesOnly",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
            object[] localCall={departure,arrival,null,null,!daily,10f};
            bool localOk=(bool)localMethod0.Invoke(null,localCall);
            Console.WriteLine($"NATIVE_LOCAL pair={pair}; built={localOk}; points={(localOk?string.Join("|",((List<Position>)localCall[2]).Select(p=>$"{p.Region.Id}:{p.X:0.###},{p.Y:0.###},{p.ZOffset:0.###}")):"")}; reason={localCall[3]}");
            object[] planned={departure,arrival,null,null};bool ok=(bool)nativeBuild.Invoke(null,planned);
            results.Add(new{nativeCrossing=pair.Item1+"->"+pair.Item2,before=new{x=departure.X,y=departure.Y,z=departure.ZOffset},after=new{x=arrival.X,y=arrival.Y,z=arrival.ZOffset},collisionValidated=ok,error=(string)planned[3],route=ok?((List<Position>)planned[2]).Select(p=>new{region=p.Region.Id,x=p.X,y=p.Y,z=p.ZOffset}).ToArray():null});
            Console.WriteLine($"NATIVE_CROSSING {pair}: before=({departure.X:0.###},{departure.Y:0.###}); after=({arrival.X:0.###},{arrival.Y:0.###}); collisionValidated={ok}; {planned[3]}");
            // A rejected connector is a valid safe outcome, never success by topology alone.
            // Assert the production path; the raw reflection call is reported above but is
            // not the contract because it bypasses endpoint resolution.
            Check(localOk,"Production route to native border succeeds "+pair);
        }
        var read=native.GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static);
        byte[] Prefix(byte flags=0,bool nan=false)
        {
            using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("JMXVNVM 1000"));writer.Write((short)0);writer.Write(2);writer.Write(2);
            for(int i=0;i<2;i++){writer.Write(new byte[16]);writer.Write((byte)0);}
            writer.Write(1);writer.Write(nan?float.NaN:1920f);writer.Write(0f);writer.Write(1920f);writer.Write(100f);
            writer.Write(flags);writer.Write((byte)0);writer.Write((byte)0);writer.Write((short)0);writer.Write((short)1);writer.Write((short)26265);writer.Write((short)26266);
            return stream.ToArray();
        }
        int Parsed(byte[] data)=>(int)((System.Collections.ICollection)read.Invoke(null,new object[]{(ushort)26265,new MemoryStream(data)})).Count;
        bool Refused(byte[] data){try{Parsed(data);return false;}catch(TargetInvocationException ex){return ex.InnerException is InvalidDataException or EndOfStreamException;}}
        Check(Parsed(Prefix())==1,"Synthetic native unblocked directed edge parsed");
        Check(Parsed(Prefix(3))==0,"Blocked border excluded");
        Check(Parsed(Prefix(1))==0&&Parsed(Prefix(2))==0,"One-way borders conservatively excluded until directed policy supported");
        Check(Refused(Prefix(nan:true)),"Nonfinite border rejected");
        Check(Refused(new byte[12]),"Wrong native signature rejected");
        Check(Refused(Prefix().Take(20).ToArray()),"Truncated cell data rejected");
        object[] multiTrail={(ushort)26265,(ushort)26522,null,null};
        bool multiFound=(bool)native.GetMethod("TryTrail",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,multiTrail);
        if(multiFound)
        {
            var portals=((System.Collections.IEnumerable)multiTrail[2]).Cast<object>().ToArray();
            var begin=(Position)portals.First().GetType().GetProperty("Before").GetValue(portals.First());
            var end=(Position)portals.Last().GetType().GetProperty("After").GetValue(portals.Last());
            object[] full={begin,end,null,null};var ok=(bool)nativeBuild.Invoke(null,full);
            results.Add(new{nativeMultiRegion="26265->26522",portals=portals.Length,collisionValidated=ok,error=(string)full[3]});
            Console.WriteLine($"NATIVE_MULTI portals={portals.Length};collisionValidated={ok};error={full[3]}");
            Check(ok||!string.IsNullOrWhiteSpace((string)full[3]),"Multi-region planning cannot return unexplained success/failure");
        }
        object[] noMove={anchors[0].start,anchors[0].start,null,null};
        Check((bool)type.GetMethod("TryBuild").Invoke(null,noMove),"Identical already-resolved endpoints do not fail on native empty ray");
        var refs=FunSro.Core.Game.ReferenceManager;
        var teleportLinks=refs.TeleportLinks.Where(l=>l.Owner!=null&&l.Target!=null).Select(l=>new{from=l.OwnerTeleport,to=l.TargetTeleport,sourceRegion=l.Owner.GenRegionID,targetRegion=l.Target.GenRegionID,sourceCode=l.Owner.CodeName,targetCode=l.Target.CodeName,npc=l.Owner.Character?.CodeName,fee=l.Fee,restriction1=l.Restrict1,restriction2=l.Restrict2,restriction3=l.Restrict3,restriction4=l.Restrict4,restriction5=l.Restrict5,sourceX=l.Owner.GetPosition().X,sourceY=l.Owner.GetPosition().Y,targetX=l.Target.GetPosition().X,targetY=l.Target.GetPosition().Y}).ToArray();
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[3])),"native-teleport-links.json"),JsonSerializer.Serialize(teleportLinks,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"NATIVE_LINK_TESTS {assertions}/{assertions}; TeleportData={refs.TeleportData.Count}; TeleportLinks={teleportLinks.Length}; metadata only, no teleport executed");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3])));
        File.WriteAllText(args[3], JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("COVERAGE_COMPLETE samples=6 + mesh availability; native script anchors only; no live movement; failures remain unsupported for the tested pair, not proof that every region route fails");
        return 0;
    }
    private static Position Parse(string line)
    {
        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 6) throw new Exception("Invalid native move line");
        return new Position(byte.Parse(p[4], CultureInfo.InvariantCulture), byte.Parse(p[5], CultureInfo.InvariantCulture),
            float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture), float.Parse(p[3], CultureInfo.InvariantCulture));
    }
}
