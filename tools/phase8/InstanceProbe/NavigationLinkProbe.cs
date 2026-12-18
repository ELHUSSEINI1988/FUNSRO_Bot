using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Mathematics;
using FunSro.NavMeshApi.Extensions;

namespace InstanceProbe;
internal static class NavigationLinkProbe
{
 private static int Region19026(string[] args,Assembly assembly,IDictionary topology)
 {
  int checks=0;void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
  var hashes=new List<object>();
  foreach(ushort id in new ushort[]{19026,19025})
  {
   Check(NavMeshManager.TryGetNavMeshTerrain((RID)id,out var mesh),"Original NVM available "+id);
   Game.DataPk2.TryGetFile($@"navmesh\nv_{id:X4}.nvm",out var file);using var stream=file.OpenRead().GetStream();
   hashes.Add(new{id,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)),cells=mesh.Cells.Count});
  }
  var pathfinder=assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
  var start=new Position(-9993,-3264.5f);start.TryGetNavMeshTransform(out var original);
  var reachable=new HashSet<FunSro.NavMeshApi.Cells.NavMeshCell>{original.Cell};var pending=new Queue<FunSro.NavMeshApi.Cells.NavMeshCell>();pending.Enqueue(original.Cell);
  while(pending.Count>0){var cell=pending.Dequeue();foreach(var edge in cell.Edges){if(edge is not FunSro.NavMeshApi.Edges.NavMeshEdgeInternal||edge.IsBlockedFrom(cell))continue;var next=edge.GetRemoteCell(cell);if(next!=null&&next.NavMesh==original.NavMesh&&reachable.Add(next))pending.Enqueue(next);}}
  var portals=new List<object>();int crossings=0;
  foreach(var portal in (IEnumerable)topology[(ushort)19026])
  {
   var type=portal.GetType();if((ushort)type.GetProperty("To").GetValue(portal)!=19025)continue;
   var a=(Position)type.GetProperty("Before").GetValue(portal);var b=(Position)type.GetProperty("After").GetValue(portal);
   bool resolvedA=a.TryGetNavMeshTransform(out var from),resolvedB=b.TryGetNavMeshTransform(out var to);
   Check(resolvedA&&resolvedB&&NavMeshManager.Raycast(new(from),new(to),NavMeshRaycastType.Move,out _),"Native reciprocal crossing "+(++crossings));
   NavMeshRaycastHit hit=null;bool direct=NavMeshManager.Raycast(new(original),new(from),NavMeshRaycastType.Move,out hit);
   object[] approach={start,a,null,null,false,10f};bool local=(bool)pathfinder.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,approach);
   object[] after={b,new Position(-10362.5f,-3448.5f),null,null,false,10f};bool onward=(bool)pathfinder.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,after);
   object collision=null;
   if(hit!=null){var p=new Position((Region)(ushort)hit.Region,hit.Position.X,hit.Position.Z,hit.Position.Y);float? ground=null;if(NavMeshManager.TryGetNavMeshTerrain(hit.Region,out var terrain)){var at=hit.Position;if(terrain.TryFindHeight(ref at))ground=at.Y;}collision=new{x=p.X,y=p.Y,rawEdgeHeight=p.ZOffset,nativeTerrainHeight=ground,region=p.Region.Id,cell=hit.Cell?.ToString(),edge=hit.Edge?.Index,flags=hit.Edge?.Flag.ToString(),instance=hit.Instance?.ToString()};}
   portals.Add(new{number=crossings,before=new{x=a.X,y=a.Y,z=from.Offset.Y,cell=from.Cell.ToString()},after=new{x=b.X,y=b.Y,z=to.Offset.Y,cell=to.Cell.ToString()},sameTerrainComponent=reachable.Contains(from.Cell),direct,firstDirectCollision=collision,localApproach=local,approachError=approach[3],destinationSide=onward,destinationError=after[3]});
  }
  Check(crossings==7,"Seven original border crossings, not a missing region link");
  var samples=new List<object>();
  foreach(var test in new[]{(new Position(-9993,-3264.5f),new Position(-10175.5f,-3432),false,"Recorded approach remains blocked"),(new Position(-10175.5f,-3432),new Position(-10176.5f,-3432),true,"Exact crossing valid"),(new Position(-10176.5f,-3432),new Position(-10362.5f,-3448.5f),true,"Destination-side local route valid")})
  {
   object[] call={test.Item1,test.Item2,null,null,false,10f};bool valid=(bool)pathfinder.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,call);
   Check(valid==test.Item3,test.Item4);samples.Add(new{from=new{x=test.Item1.X,y=test.Item1.Y},to=new{x=test.Item2.X,y=test.Item2.Y},valid,error=call[3]});
  }
  File.WriteAllText(Path.Combine(args[3],"19026-final-validation.json"),JsonSerializer.Serialize(new{checks,hashes,source=new{x=start.X,y=start.Y,z=original.Offset.Y,cell=original.Cell.ToString()},sourceComponentCells=reachable.Count,portals,samples,fullRouteAccepted=false,liveAttempted=false},new JsonSerializerOptions{WriteIndented=true}));
  Console.WriteLine($"REGION19026 {checks}/{checks}; approach rejected correctly; full route BLOCKED, no live send");return 0;
 }
 public static int Run(string[] args)
 {
  if (args.Length > 4 && args[4] == "obstacle-integration")
      return ContinuousObstacleProbe.Integration(args[2]);
  if (args.Length > 4 && args[4] == "patrol-receipt")
      return ContinuousObstacleProbe.PatrolReceipt();
  if (args.Length > 4 && args[4] == "patrol-correction")
      return ContinuousObstacleProbe.PatrolCorrection(args[2]);
  if (args.Length > 4 && args[4] == "movement-admission")
      return ContinuousObstacleProbe.MovementAdmission();
  if (args.Length > 4 && args[4] == "patrol-reconnect")
      return ContinuousObstacleProbe.PatrolReconnect();
  if (args.Length > 4 && args[4] == "patrol-transport-lock")
      return ContinuousObstacleProbe.PatrolTransportLock();
  if (args.Length > 4 && args[4] == "buff-registration")
      return ContinuousObstacleProbe.BuffRegistration(args[2]);
  if (args.Length > 4 && args[4] == "buff-wire")
      return MaintenanceWireProbe.Buff();
  if (args.Length > 4 && args[4] == "town-receipts")
      return MaintenanceWireProbe.TownReceipts();
  if (args.Length > 4 && args[4] == "return-reference")
      return ShopReferenceProbe.Run(args);
  if (args.Length > 4 && args[4] == "ordinary-return")
      return MaintenanceWireProbe.OrdinaryReturn();
  if (args.Length > 4 && args[4] == "patrol-lifecycle")
      return MaintenanceWireProbe.PatrolLifecycle(args[2], args[3], args.Length > 5 ? args[5] : "success");
  if (args.Length > 4 && args[4] == "continuous-targets")
  {
      ShopReferenceProbe.Run(args);
      return MaintenanceWireProbe.PatrolLifecycle(args[2], args[3], "success", selectTargets: true);
  }
  if(args.Length>4&&args[4]=="minimap-freeze")
  {
   int freezeChecks=0;void FreezeCheck(bool ok,string label){if(!ok)throw new InvalidOperationException(label);freezeChecks++;Console.WriteLine("PASS "+label);}
   FunSro.Core.Objects.Spawn.SpawnedEntity Actor(){var e=new FunSro.Core.Objects.Spawn.SpawnedEntity();e.Movement.Source=new Position(-8688,-802);e.State.RunSpeed=100;e.State.WalkSpeed=100;return e;}
   var start=new Position(-8688,-802);var target=new Position(-8668,-802);
   var normal=Actor();normal.Move(target);normal.Update(500);
   FreezeCheck(normal.Movement.Moving&&normal.Position.DistanceTo(start)>1&&normal.Position.DistanceTo(target)>1,"Normal model tick interpolates with no client observation");
   normal.Update(3000);var expired=normal.Position;normal.Update(1000);
   FreezeCheck(!normal.Movement.Moving&&expired.DistanceTo(target)<.01&&normal.Position.DistanceTo(expired)<.01,"Timer expiry freezes at destination without any server arrival");
   var cancelled=Actor();cancelled.Move(target);cancelled.Update(200);cancelled.StopMoving();var stoppedAt=cancelled.Position;cancelled.Update(1000);
   FreezeCheck(!cancelled.Movement.Moving&&cancelled.Position.DistanceTo(stoppedAt)<.01,"Explicit local stop freezes before target, not obstacle evidence");
   var corrected=Actor();corrected.Move(target);corrected.Update(500);var fix=new Position(-8686,-802);corrected.SetSource(fix);
   FreezeCheck(corrected.Position.DistanceTo(fix)<.01&&corrected.Movement.Moving,"Source correction rebases estimate but need not stop movement");
   corrected.StopMoving(fix);corrected.Update(1000);
   FreezeCheck(corrected.Position.DistanceTo(fix)<.01&&!corrected.Movement.Moving,"Stopped position input freezes at supplied position; cause not encoded");
   var unobservedObstacle=Actor();unobservedObstacle.Move(target);unobservedObstacle.Update(500);
   FreezeCheck(unobservedObstacle.Position.DistanceTo(start)>1,"Model has no physical obstacle input: silent real blockage cannot be inferred from Source");
   Directory.CreateDirectory(args[3]);File.WriteAllText(Path.Combine(args[3],"minimap-freeze.json"),JsonSerializer.Serialize(new{freezeChecks,syntheticModelOnly=true,liveObstacleProven=false,productionChanges=false}));
   Console.WriteLine("MINIMAP_FREEZE_PASS "+freezeChecks+"/"+freezeChecks+"; no live motion or physical-stuck claim");return 0;
  }
  ShopReferenceProbe.Run(args);Directory.CreateDirectory(args[3]);
  if (args.Length > 4 && args[4] == "town-entry")
      return ContinuousObstacleProbe.TownEntry(args[2]);
  if (args.Length > 4 && args[4] == "town-wire")
      return MaintenanceWireProbe.Town(args[2]);
  if (args.Length > 4 && args[4] == "town-return")
      return MaintenanceWireProbe.TownReturn(args[2]);
  if (args.Length > 4 && args[4] == "local-obstacle")
      return LocalObstacleProbe.Run(args[2], args[3]);
  if (args.Length > 4 && args[4] == "backtrack-alternate")
      return LocalObstacleProbe.ObservedBacktrack(args[2], replay: true, failBoth: true);
  if (args.Length > 4 && args[4] == "backtrack-execution")
      return LocalObstacleProbe.ObservedBacktrack(args[2], replay: true);
  if (args.Length > 4 && args[4] == "patrol-late-stop")
      return ContinuousObstacleProbe.PatrolLateStop(args[2]);
  if (args.Length > 4 && args[4] == "observed-backtrack")
      return LocalObstacleProbe.ObservedBacktrack(args[2]);
  if (args.Length > 4 && args[4] == "return-correction")
      return LocalObstacleProbe.ReturnCorrection(args[2], args[3]);
  if (args.Length > 4 && args[4] == "return-radius-integration")
      return LocalObstacleProbe.ReturnRadiusIntegration(args[2]);
  if (args.Length > 4 && args[4] == "normal-patrol-guard")
      return LocalObstacleProbe.NormalPatrolGuard(args[2]);
if (args.Length > 4 && args[4] == "continuous-obstacle")
       return ContinuousObstacleProbe.Run(args[2]);
   if (args.Length > 4 && args[4] == "tree-obstacle")
       return TreeObstacleProbe.Run(args[2], args[3]);
  if(args.Length>4&&args[4]=="portal-envelope"){
   var start=new Position(-8748.359f,-720.23834f){ZOffset=-431.04367f};start.TryGetNavMeshTransform(out var st);
   NavMeshManager.TryGetNavMeshTerrain((RID)start.Region.Id,out var native);
   var ins=native.Instances.Single(i=>i.ID==10241);
   var es=ins.NavMeshObj.Edges.Select(e=>new{index=e.Index,type=e.GetType().Name,flag=e.Flag.ToString(),e.IsBlocked,e.IsRailing,e.HasNeighbour,e.IsGlobalLinker,linked=ins.TryGetLinkEdge(e.Index,out _),a=System.Numerics.Vector3.Transform(e.Line.Min,ins.LocalToWorld).ToString(),b=System.Numerics.Vector3.Transform(e.Line.Max,ins.LocalToWorld).ToString(),src=e.SrcCell?.ToString(),dst=e.DstCell?.ToString(),ev=e.EventZone.Flag.ToString()}).ToArray();
   var rays=new List<object>();foreach(float dx in new[]{-2f,0f,2f})foreach(float dy in new[]{-2f,0f,2f}){
    var p=new Position(start.X+dx,start.Y+dy){ZOffset=start.ZOffset};bool ok=p.TryGetNavMeshTransform(out var tr);
    bool clear=ok&&(p.DistanceTo(start)<.01||NavMeshManager.Raycast(new(tr),new(st),NavMeshRaycastType.Move,out _));
    rays.Add(new{dx,dy,ok,clear,cell=tr?.Cell?.ToString(),instance=tr?.Instance?.ToString(),height=tr?.Offset.Y});}
   var portalPlanner=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   object[] local={start,new Position(-9525,-1122),null,null,true,10f};bool localOk=(bool)portalPlanner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,local);
   object nominalExit=null;object[] protectedCall={start,new Position(-9525,-1122),1.5f,.5f,start.Region.Id,default(System.Threading.CancellationToken),null,null,null};
   bool protectedOk=(bool)portalPlanner.GetMethod("TryBuildObservedPrefix",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,protectedCall);
   if(localOk){var first=((List<Position>)local[2]).First(p=>p.DistanceTo(start)>.1);var ratio=Math.Min(1,4/start.DistanceTo(first));var candidate=new Position(start.X+(first.X-start.X)*(float)ratio,start.Y+(first.Y-start.Y)*(float)ratio){ZOffset=start.ZOffset+(first.ZOffset-start.ZOffset)*(float)ratio};candidate.TryGetNavMeshTransform(out var dest);
    var exits=new List<object>();foreach(float dx in new[]{-2f,0f,2f})foreach(float dy in new[]{-2f,0f,2f}){var p=new Position(start.X+dx,start.Y+dy){ZOffset=start.ZOffset};bool resolve=p.TryGetNavMeshTransform(out var tr);NavMeshRaycastHit hit=null;bool safe=resolve&&NavMeshManager.Raycast(new(tr),new(dest),NavMeshRaycastType.Move,out hit);exits.Add(new{dx,dy,safe,hit=hit?.ToString()});}
    nominalExit=new{x=candidate.X,y=candidate.Y,z=candidate.ZOffset,centerClear=NavMeshManager.Raycast(new(st),new(dest),NavMeshRaycastType.Move),marginExitRays=exits};}
   int portalChecks=0;void PortalCheck(bool v,string label){if(!v)throw new InvalidOperationException(label);portalChecks++;Console.WriteLine("PASS "+label);}
   PortalCheck(ins.NavMeshObj.GlobalEdges.Single(e=>e.Index==1).IsBlocked,"Original portal GE1 is blocked, not an invented outline");
   PortalCheck(!protectedOk&&((string)protectedCall[7]).Contains("Bagh_City_Portal01"),"Unchanged full margin remains rejected, no forced bypass");
   PortalCheck(localOk,"Existing planner supplies nominal centre exit without fixed bypass");
   File.WriteAllText(Path.Combine(args[3],"portal-envelope.json"),JsonSerializer.Serialize(new{portalChecks,start=new{x=start.X,y=start.Y,z=start.ZOffset,localX=start.XOffset,localY=start.YOffset},startCell=st.Cell.ToString(),startInstance=st.Instance?.ToString(),startHeight=st.Offset.Y,instance=ins.ToString(),edges=es,rays,nominalExit,protectedOk,error=protectedCall[7]},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("PORTAL_ENVELOPE local proof complete; NO live move authorized by failed margin");return 0;
  }

  if(args.Length>4&&args[4]=="uncertainty-validate")
  {
   var uncertainPlanner=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   var areaMethod=uncertainPlanner.GetMethod("CheckObservedEnvelope",BindingFlags.Static|BindingFlags.NonPublic);
   var prefixMethod=uncertainPlanner.GetMethod("TryBuildObservedPrefix",BindingFlags.Static|BindingFlags.NonPublic);
   int uncertaintyChecks=0; void UncertaintyCheck(bool ok,string name){if(!ok)throw new InvalidOperationException(name);uncertaintyChecks++;Console.WriteLine("PASS "+name);}
   var areas=new List<object>();
   foreach(var fixture in new[]{(-8688f,-802f,true),(-8700f,-820f,false),(-8700f,-800f,true),(-8687f,-805f,false),(-25919f,-802f,false)})
   {
    var p=new Position(fixture.Item1,fixture.Item2);object[] call={p,p,2f,default(System.Threading.CancellationToken),null};
    bool clear=(bool)areaMethod.Invoke(null,call);areas.Add(new{x=p.X,y=p.Y,clear,error=call[4]});
    UncertaintyCheck(clear==fixture.Item3,"Whole native envelope fixture "+p.X+","+p.Y+" expected="+fixture.Item3);
   }
   var observed=new Position(-8688,-802);object[] observedCall={observed,new Position(-9525,-1122),1.5f,.5f,observed.Region.Id,default(System.Threading.CancellationToken),null,null,null};
   bool accepted=(bool)prefixMethod.Invoke(null,observedCall);
   UncertaintyCheck(accepted,"Existing fine-grid A* finds common-clearance alternative");
   var nativePoints=(List<Position>)observedCall[6];var previous=observed;
   UncertaintyCheck(nativePoints.Count<=5&&nativePoints.Count>0,"Bounded prefix, no manual waypoint input");
   foreach(var point in nativePoints){object[] call={previous,point,2f,default(System.Threading.CancellationToken),null};UncertaintyCheck((bool)areaMethod.Invoke(null,call)&&previous.DistanceTo(point)<=5.01,"Every step retains whole inflated envelope and native connectivity");previous=point;}
   using(var audit=JsonDocument.Parse((string)observedCall[8]))UncertaintyCheck(audit.RootElement.GetProperty("alternativeChosen").GetBoolean()&&audit.RootElement.GetProperty("inflatedHalfWidth").GetSingle()==2,"Native collision reroutes; full 1.5m uncertainty plus .5m buffer retained");
   object[] wrongRegion={observed,new Position(-9525,-1122),1.5f,.5f,(ushort)0,default(System.Threading.CancellationToken),null,null,null};
   UncertaintyCheck(!(bool)prefixMethod.Invoke(null,wrongRegion)&&wrongRegion[6]==null,"Region disagreement rejected before route publication");
   object[] badReading={observed,new Position(-9525,-1122),float.NaN,.5f,observed.Region.Id,default(System.Threading.CancellationToken),null,null,null};
   UncertaintyCheck(!(bool)prefixMethod.Invoke(null,badReading)&&badReading[6]==null,"Invalid observation uncertainty rejected");
   using var stop=new System.Threading.CancellationTokenSource();stop.Cancel();
   object[] cancelled={observed,new Position(-9525,-1122),1.5f,.5f,observed.Region.Id,stop.Token,null,null,null};
   UncertaintyCheck(!(bool)prefixMethod.Invoke(null,cancelled)&&cancelled[6]==null&&(string)cancelled[7]=="Cancelled","Stop cancels preflight, publishes no movement prefix");
   File.WriteAllText(Path.Combine(args[3],"uncertainty-validation.json"),JsonSerializer.Serialize(new{uncertaintyChecks,areas,currentAccepted=accepted,error=observedCall[7],audit=observedCall[8],points=nativePoints.Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset})},new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine("UNCERTAINTY_PASS "+uncertaintyChecks+"/"+uncertaintyChecks+"; real Data.pk2; no transport or live arrival claim");return 0;
  }

  if(args.Length>4&&args[4]=="uncertainty-inspect")
  {
   var planner=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   Position ResolveObserved(Position p){object[] r={p,"ObservedStartGeometry",null,null};if(!(bool)planner.GetMethod("TryResolveEndpoint",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,r))throw new Exception((string)r[3]);return (Position)r[2];}
   var evidence=new List<object>();
   foreach(float hint in new[]{0f,-432.3827f})
   {
    var uncertainSource=ResolveObserved(new Position(-8688,-802){ZOffset=hint});
    object[] build={uncertainSource,new Position(-9525,-1122),null,null,true,10f};
    if(!(bool)planner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,build))throw new Exception((string)build[3]);
    var next=((List<Position>)build[2]).First(p=>p.DistanceTo(uncertainSource)>.5);
    int n=(int)Math.Ceiling(uncertainSource.DistanceTo(next)/5);
    var first=new Position(uncertainSource.X+(next.X-uncertainSource.X)/n,uncertainSource.Y+(next.Y-uncertainSource.Y)/n){ZOffset=uncertainSource.ZOffset+(next.ZOffset-uncertainSource.ZOffset)/n};
    first.TryGetNavMeshTransform(out var targetTransform);
    foreach(float dx in new[]{-1.5f,0f,1.5f})foreach(float dy in new[]{-1.5f,0f,1.5f})
    {
     var edge=ResolveObserved(new Position(uncertainSource.X+dx,uncertainSource.Y+dy){ZOffset=hint});edge.TryGetNavMeshTransform(out var from);
     bool clear=NavMeshManager.Raycast(new(from),new(targetTransform),NavMeshRaycastType.Move,out var hit);
     evidence.Add(new{hint,dx,dy,x=edge.X,y=edge.Y,z=edge.ZOffset,cell=from.Cell?.ToString(),instance=from.Instance?.ToString(),target=new{x=first.X,y=first.Y,z=first.ZOffset,cell=targetTransform.Cell?.ToString()},clear,hit=hit?.ToString(),hitWorld=hit?.World.ToString()});
    }
   }
   File.WriteAllText(Path.Combine(args[3],"uncertainty-inspect.json"),JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine("Uncertainty native evidence saved; no movement or assumed actual height");return 0;
  }
    if(args.Length>4&&args[4]=="adaptive-recovery")
    {
     int adaptiveChecks=0;void AdaptiveCheck(bool ok,string name){if(!ok)throw new Exception(name);adaptiveChecks++;Console.WriteLine("PASS "+name);}
     var adaptiveAssembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
     var planner=adaptiveAssembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
     var trustedStart=new Position(-8642.2f,-743.5f){ZOffset=-432.6435f};var goal=new Position(-8690,-820){ZOffset=-432.39645f};
     trustedStart.TryGetNavMeshTransform(out var a);goal.TryGetNavMeshTransform(out var b);
     AdaptiveCheck(!NavMeshManager.Raycast(new(a),new(b),NavMeshRaycastType.Move,out var hit)&&hit?.Instance?.NavMeshObj.Name=="Bagh_City_Rgate01","Native collision at trusted-trustedStart fixture, not missing telemetry inference");
     object[] call={trustedStart,goal,null,null,false,10f};bool found=(bool)planner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,call);
     AdaptiveCheck(found,"Existing local A* finds alternative from corrected trustedStart");
     var points=(List<Position>)call[2];object[] verify={trustedStart,goal,points,null};
     AdaptiveCheck((bool)planner.GetMethod("Validate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,verify),"Every alternative segment retains native collision/height validation");
     AdaptiveCheck(points.Count>1 && points[0].DistanceTo(goal)>1,"Blocked direct segment not reused; region remains available");
     var unusable=goal;unusable.ZOffset=float.NaN;
     object[] noRoute={trustedStart,unusable,null,null,false,10f};
     AdaptiveCheck(!(bool)planner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,noRoute),"Unusable target height rejected without fabricated alternative (not an enclosed-region claim)");
     var previousBot=Kernel.Bot;try
     {
      Kernel.Bot=new Bot{TokenSource=new System.Threading.CancellationTokenSource()};Kernel.Bot.TokenSource.Cancel();Kernel.OfflineMode=false;
      object[] cancelled={trustedStart,goal,null,null,false,10f};
      AdaptiveCheck(!(bool)planner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,cancelled)&&((string)cancelled[3]).Contains("cancelled"),"Existing planner observes Stop token before publishing detour (no transport exists)");
     }finally{Kernel.OfflineMode=true;Kernel.Bot?.TokenSource?.Dispose();Kernel.Bot=previousBot;}
     File.WriteAllText(Path.Combine(args[3],"adaptive-native.json"),JsonSerializer.Serialize(new{adaptiveChecks,trustedStart,goal,obstacle=hit.ToString(),points=points.Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset,region=p.Region.Id}),noRouteError=noRoute[3]},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
     Console.WriteLine($"ADAPTIVE_NATIVE_PASS adaptiveChecks={adaptiveChecks}; synthetic trusted trustedStart plus real Data.pk2; NO live send");return 0;
    }
  if(args.Length>4&&args[4]=="gate-interaction")
  {
   int interactionChecks=0;void InteractionCheck(bool ok,string name){if(!ok)throw new InvalidOperationException(name);interactionChecks++;Console.WriteLine("PASS "+name);}
   var gate=Game.ReferenceManager.TeleportData.Single(g=>g.ID==175);
   var link=gate.GetLinks().Single(l=>l.TargetTeleport==248);
   InteractionCheck(gate.AssocRefObjId==26995&&gate.Character.TypeID1==4&&gate.GenRegionID==23088,"Reference175 -> Type4 object26995 in23088");
   InteractionCheck(link.Target.CodeName=="GATE_AR"&&link.Target.GenRegionID==22618&&link.Fee==10000&&link.Restrict1==1&&link.Data1_1==116&&link.Data1_2==999,"Native248 destination, fee and level restriction retained");
   Position? physicalGate=null;
   if(Game.MediaPk2.TryGetFile(@"server_dep\silkroad\textdata\teleportbuilding.txt",out var buildingFile))
    foreach(var line in buildingFile.ReadAllText().Split('\n'))
    {var cols=line.Trim().Split('\t');if(cols.Length>45&&cols[1]==gate.AssocRefObjId.ToString())
     {Console.WriteLine("NATIVE_GATE_REFERENCE_POSITION columns41..45="+string.Join(",",cols.Skip(41).Take(5)));physicalGate=new Position(ushort.Parse(cols[41]),float.Parse(cols[43]),float.Parse(cols[45]),float.Parse(cols[44]));}}
   InteractionCheck(physicalGate.HasValue&&physicalGate.Value.DistanceTo(gate.GetPosition())>50,"Native object position differs from arrival point by more than50m");
   InteractionCheck(gate.Character.TeleportObjectPosition.HasValue&&gate.Character.TeleportObjectPosition.Value.DistanceTo(physicalGate.Value)<.01,"Reference loader preserves Type4 object coordinates independently");
   InteractionCheck(Math.Abs(gate.GetApproachPosition().DistanceTo(physicalGate.Value)-25)<.01&&gate.GetPosition().ZOffset==863,"Approach uses object position while arrival remains unchanged");
   var kark=Game.ReferenceManager.TeleportData.Single(g=>g.ID==253);
   InteractionCheck(kark.GetApproachPosition().DistanceTo(kark.GetPosition())<.01,"Already-near native gate approach preserved without per-gate hardcoding");
   var localPlanner=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   // Bounded diagnostic approach toward the object, not into its static centre.
   var arrivalPoint=gate.GetPosition();var objectPoint=physicalGate.Value;
   var standDistance=25f;var objectDistance=(float)objectPoint.DistanceTo(arrivalPoint);
   var surveyPoint=new Position(objectPoint.X+(arrivalPoint.X-objectPoint.X)*standDistance/objectDistance,objectPoint.Y+(arrivalPoint.Y-objectPoint.Y)*standDistance/objectDistance){ZOffset=arrivalPoint.ZOffset};
   object[] approachArgs={arrivalPoint,surveyPoint,null,null,false,2f};
   bool approach=(bool)localPlanner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,approachArgs);
   if(!approach)
   {Console.WriteLine("Fine grid approach rejected: "+approachArgs[3]);approachArgs[5]=10f;approach=(bool)localPlanner.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,approachArgs);}
   physicalGate.Value.TryGetNavMeshTransform(out var physicalTransform);gate.GetPosition().TryGetNavMeshTransform(out var arrivalTransform);
   Console.WriteLine($"GATE_NVM sourceResolved={arrivalTransform?.Cell!=null};sourceHeight={arrivalTransform?.Offset.Y};objectResolved={physicalTransform?.Cell!=null};objectHeight={physicalTransform?.Offset.Y};objectCell={physicalTransform?.Cell}");
   InteractionCheck(approach,"Existing local NavMesh reaches bounded survey point25m from native object: "+approachArgs[3]);
   File.WriteAllText(Path.Combine(args[3],"actual-gate-approach.json"),JsonSerializer.Serialize(new{arrival=new{x=gate.GetPosition().X,y=gate.GetPosition().Y,z=gate.GetPosition().ZOffset},physical=new{x=physicalGate.Value.X,y=physicalGate.Value.Y,z=physicalGate.Value.ZOffset},survey=new{x=surveyPoint.X,y=surveyPoint.Y,z=surveyPoint.ZOffset},points=((List<Position>)approachArgs[2]).Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset,region=p.Region.Id})},new JsonSerializerOptions{WriteIndented=true}));
   var saved=Game.Player;var actor=new Player(0){Level=127};typeof(Game).GetProperty("Player").SetValue(null,actor);
   FunSro.Core.Network.IPacketHandler Handler(string name)=>(FunSro.Core.Network.IPacketHandler)Activator.CreateInstance(typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent."+name,true),true);
   FunSro.Core.Network.Packet Request(uint uid){var p=new FunSro.Core.Network.Packet(0x705A);p.WriteUInt(uid);p.WriteByte(2);p.WriteUInt(248);p.Lock();return p;}
   try
   {
    // Fixture UID is explicitly synthetic; never exported as live gate evidence.
    const uint fixtureUid=0x01234567;
    var spawn=new FunSro.Core.Network.Packet(0x3015);spawn.WriteUInt(gate.AssocRefObjId);spawn.WriteUInt(fixtureUid);spawn.WriteUShort(gate.GenRegionID);
    spawn.WriteFloat(gate.GenPos_X);spawn.WriteFloat(gate.GenPos_Z);spawn.WriteFloat(gate.GenPos_Y);spawn.WriteShort(0);
    spawn.WriteByte(0);spawn.WriteByte(0);spawn.WriteByte(0);spawn.WriteByte(1);spawn.WriteUInt(0);spawn.WriteUInt(0);spawn.WriteByte(1);spawn.Lock();
    Handler("Entity.EntitySingleSpawnResponse").Invoke(spawn);
    var portal=FunSro.Core.Components.SpawnManager.GetEntity<FunSro.Core.Objects.Spawn.SpawnedPortal>(fixtureUid);
    InteractionCheck(portal!=null&&portal.Id==26995&&portal.UniqueId!=175&&portal.UniqueId!=26995,"Real spawn handler separates reference IDs from fixture runtime UID");
    InteractionCheck(portal.Links.Any(l=>l.TargetTeleport==248)&&portal.Movement.Source.DistanceTo(gate.GetPosition())<.01,"Spawned portal binds reference links and exact native source position");
    var selected=new FunSro.Core.Network.Packet(0xB045);selected.WriteByte(1);selected.WriteUInt(fixtureUid);selected.Lock();
    Handler("Action.ActionSelectResponse").Invoke(selected);
    InteractionCheck(Game.SelectedEntity==portal,"Native selection response resolves Type4 through Bionic lookup");
    var requestHandler=Handler("Teleport.TeleportRequest");
    requestHandler.Invoke(Request(175));InteractionCheck(actor.Teleportation==null,"Gate reference175 is not accepted as runtime UID");
    requestHandler.Invoke(Request(26995));InteractionCheck(actor.Teleportation==null,"Object reference26995 is not accepted as runtime UID");
    requestHandler.Invoke(Request(fixtureUid));InteractionCheck(actor.Teleportation?.Destination?.ID==248,"Native client request decoder binds observed UID to destination248");
    var despawn=new FunSro.Core.Network.Packet(0x3016);despawn.WriteUInt(fixtureUid);despawn.Lock();Handler("Entity.EntitySingleDespawnResponse").Invoke(despawn);
    InteractionCheck(!FunSro.Core.Components.SpawnManager.TryGetEntity<FunSro.Core.Objects.Spawn.SpawnedPortal>(fixtureUid,out _)&&Game.SelectedEntity==null,"Native despawn removes portal and current selection");
    actor.Teleportation=null;requestHandler.Invoke(Request(fixtureUid));InteractionCheck(actor.Teleportation==null,"Late request cannot resolve despawned UID");
    FunSro.Core.Components.SpawnManager.Clear();InteractionCheck(FunSro.Core.Components.SpawnManager.GetEntity<FunSro.Core.Objects.Spawn.SpawnedPortal>(fixtureUid)==null,"Session spawn clear retains no old gate UID");
   }
   finally{typeof(Game).GetProperty("Player").SetValue(null,saved);FunSro.Core.Components.SpawnManager.Clear();}
   File.WriteAllText(Path.Combine(args[3],"gate-interaction.json"),JsonSerializer.Serialize(new{interactionChecks,reference=175,objectReference=26995,destination=248,fixtureOnly=true,liveUid=(uint?)null,liveAttempted=false,packetSubmitted=false},new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine($"GATE_INTERACTION_OFFLINE_PASS {interactionChecks}/{interactionChecks}; handler-only fixtures, not native-client or server acceptance evidence");return 0;
  }
  if(args.Length>4&&args[4]=="gate-catalog")
  {
   int regionChecks=0;
   foreach(var test in new[]{("-32768",true,(ushort)32768),("-32767",true,(ushort)32769),("-1",true,ushort.MaxValue),("0",true,(ushort)0),("23088",true,(ushort)23088),("65535",true,ushort.MaxValue),("65536",false,(ushort)0),("-32769",false,(ushort)0),("bad",false,(ushort)0),("",false,(ushort)0)})
   {
    var record=new FunSro.Core.Client.ReferenceObjects.RefTeleport();
    bool loaded=record.Load(new FunSro.Core.Client.ReferenceParser($"1\t175\tGATE_TEST\t26995\tZONE_TEST\t{test.Item1}\t663\t863\t526\t0\t0\t0"));
    if(loaded!=test.Item2||(loaded&&record.GenRegionID!=test.Item3))throw new InvalidOperationException("Signed region regression: "+test.Item1);
    regionChecks++;
   }
   Console.WriteLine($"SIGNED_REGION_PASS {regionChecks}/{regionChecks}; signed/unsigned boundaries, malformed and overflow rejected");
   var gates=Game.ReferenceManager.TeleportData.Select(g=>new {
    g.ID,g.Service,g.CodeName,g.AssocRefObjId,g.ZoneName128,zone=g.ZoneName,
    region=g.GenRegionID,localX=g.GenPos_X,localY=g.GenPos_Y,x=g.GetPosition().X,y=g.GetPosition().Y,height=g.GenPos_Z,
    referenceObject=g.Character?.CodeName,type=g.Character==null?null:$"{g.Character.TypeID1}/{g.Character.TypeID2}/{g.Character.TypeID3}/{g.Character.TypeID4}",
    runtimeAvailability="UNVERIFIED",runtimeUid=(uint?)null
   }).ToArray();
   var links=Game.ReferenceManager.TeleportLinks.Select(l=>new {
    l.Service,l.OwnerTeleport,l.TargetTeleport,l.Fee,l.RestrictBindMethod,l.CheckResult,
    restrictions=new[]{new[]{l.Restrict1,l.Data1_1,l.Data1_2},new[]{l.Restrict2,l.Data2_1,l.Data2_2},new[]{l.Restrict3,l.Data3_1,l.Data3_2},new[]{l.Restrict4,l.Data4_1,l.Data4_2},new[]{l.Restrict5,l.Data5_1,l.Data5_2}},
    resolved=l.Owner!=null&&l.Target!=null
   }).ToArray();
   var optional=Game.ReferenceManager.OptionalTeleports.Values.Select(o=>new{o.ID,o.Service,o.ObjName128,o.ZoneName128,region=o.Region.Id,o.Pos_X,o.Pos_Y,o.Pos_Z,o.WorldID,o.LevelMin,o.LevelMax,o.Param1,o.Param2,o.Param3}).ToArray();
   var resources=new List<object>();
   foreach(var name in new[]{"teleportbuilding.txt","teleportdata.txt","teleportlink.txt","refoptionalteleport.txt"})
   {
    string path=@"server_dep\silkroad\textdata\"+name;
    if(!Game.MediaPk2.TryGetFile(path,out var resource))throw new InvalidOperationException("Missing native reference "+path);
    using var stream=resource.OpenRead().GetStream();resources.Add(new{path,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))});
   }
   var options=new JsonSerializerOptions{WriteIndented=true};
   File.WriteAllText(Path.Combine(args[3],"client-gate-catalog.json"),JsonSerializer.Serialize(new{schema=1,source="owned iSRO-R v234 Media.pk2; existing Rigid ReferenceManager",resources,gates,links,optional,liveEvidence=false},options));
   foreach(uint id in new uint[]{175,176,248,253,254})
   {
    var gate=gates.Single(g=>g.ID==id);
    if(gate.type!="4/1/1/0")throw new InvalidOperationException("Expected loaded native Type4 gate "+id);
    Console.WriteLine($"GATE {id};{gate.referenceObject};{gate.type};region={gate.region};({gate.x},{gate.y},{gate.height});live=UNVERIFIED");
   }
   if(!links.Any(l=>l.OwnerTeleport==175&&l.TargetTeleport==248&&l.resolved)||!links.Any(l=>l.OwnerTeleport==253&&l.TargetTeleport==254&&l.resolved))throw new InvalidOperationException("Required native link unresolved");
   // Synthetic parser/lookup checks only. They cannot establish a server-spawned gate.
   int parserChecks=0;
   foreach(uint id in new uint[]{175,248,253,254})
   foreach(bool group in new[]{false,true})
   {
    var gate=Game.ReferenceManager.TeleportData.Single(g=>g.ID==id);
    uint uid=900000+id;var packet=new FunSro.Core.Network.Packet(0x3015);
    packet.WriteUInt(gate.AssocRefObjId);packet.WriteUInt(uid);packet.WriteUShort(gate.GenRegionID);
    packet.WriteFloat(gate.GenPos_X);packet.WriteFloat(gate.GenPos_Z);packet.WriteFloat(gate.GenPos_Y);packet.WriteShort(0);
    packet.WriteByte(0);packet.WriteByte(0);packet.WriteByte(0);packet.WriteByte(1);packet.WriteUInt(0);packet.WriteUInt(0);
    if(!group)packet.WriteByte(1);packet.Lock();
    FunSro.Core.Components.SpawnManager.Parse(packet,group);
    if(packet.Remaining!=0||!FunSro.Core.Components.SpawnManager.TryGetEntity<FunSro.Core.Objects.Spawn.SpawnedBionic>(p=>p.Record.CodeName==gate.Character.CodeName,out var found)||found is not FunSro.Core.Objects.Spawn.SpawnedPortal||found.UniqueId!=uid)
     throw new InvalidOperationException("Type4 parser/Bionic lookup regression "+id);
    FunSro.Core.Components.SpawnManager.TryRemove(uid,out _);parserChecks++;
   }
   Console.WriteLine($"TYPE4_SYNTHETIC_PARSE_LOOKUP_PASS {parserChecks}/{parserChecks}; single/group, actual reference IDs, synthetic runtime UIDs; no live evidence");
   Console.WriteLine($"GATE_CATALOG_PASS gates={gates.Length};links={links.Length};optional={optional.Length}; no live UID assumed, no packet submitted");return 0;
  }
  if(args.Length>8&&args[4]=="town-script")
  {
   float N(string t)=>float.Parse(t,System.Globalization.CultureInfo.InvariantCulture);
   var before=new Position(N(args[6]),N(args[7])){ZOffset=N(args[8])};
   var planner=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   if (args.Length > 10 && args[10] == "diagnose")
   {
    var movesOnly = File.ReadLines(args[5]).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Where(words => words.Length == 6 && words[0] == "move")
        .Select(words => new Position(byte.Parse(words[4]), byte.Parse(words[5]), N(words[1]), N(words[2]), N(words[3]))).ToArray();
    var index = int.Parse(args[9]);
    var segmentSource = movesOnly[index - 2];
    var target = movesOnly[index - 1];
    var resolve = planner.GetMethod("TryResolveEndpoint", BindingFlags.NonPublic | BindingFlags.Static);
    foreach (var point in new[] { segmentSource, target })
    {
     object[] parameters = { point, "Town audit", null, null };
     var valid = (bool)resolve.Invoke(null, parameters);
     Console.WriteLine($"ENDPOINT region={point.Region.Id}; xy={point.X},{point.Y}; scriptedHeight={point.ZOffset}; " +
       $"nvm={NavMeshManager.TryGetNavMeshTerrain((RID)point.Region.Id, out _)}; " +
       $"resolved={valid}; ground={(valid ? ((Position)parameters[2]).ZOffset : null)}; reason={parameters[3]}");
    }
    if (segmentSource.TryGetNavMeshTransform(out var from) && target.TryGetNavMeshTransform(out var to))
    {
     var clear = NavMeshManager.Raycast(new(from), new(to), NavMeshRaycastType.Move, out var hit);
     Console.WriteLine($"RAY clear={clear}; region={hit?.Region}; cell={hit?.Cell}; edge={hit?.Edge}; object={hit?.Instance}");
     var line = new LineF(new System.Numerics.Vector2(segmentSource.X, segmentSource.Y),
         new System.Numerics.Vector2(target.X, target.Y));
     for (var x = (int)MathF.Floor(MathF.Min(segmentSource.X, target.X) / 2); x <= MathF.Floor(MathF.Max(segmentSource.X, target.X) / 2); x++)
     for (var y = (int)MathF.Floor(MathF.Min(segmentSource.Y, target.Y) / 2); y <= MathF.Floor(MathF.Max(segmentSource.Y, target.Y) / 2); y++)
     {
      if (!new RectangleF(x * 2, y * 2, 2, 2).Intersects(line)) continue;
      var centre = new Position(x * 2 + 1, y * 2 + 1);
      if (NavMeshManager.TryGetNavMeshTerrain((RID)centre.Region.Id, out var terrain)
          && terrain.GetTile((int)(centre.XOffset / 20), (int)(centre.YOffset / 20)).IsBlocked)
       Console.WriteLine($"BLOCKED_TILE region={centre.Region.Id}; centre={centre.X},{centre.Y}");
     }
    }
    foreach (var grid in new[] { 4f, 1f, 0.5f })
    {
     object[] route = { segmentSource, target, null, null, false, grid };
     var built = (bool)planner.GetMethod("TryBuildLocal", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, route);
     Console.WriteLine($"DETOUR grid={grid}; valid={built}; reason={route[3]}");
     if (!built) continue;
     var points = (List<Position>)route[2];
     object[] validation = { segmentSource, target, points, null };
     if (!(bool)planner.GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, validation))
      throw new InvalidOperationException("Generated segment failed final native validation");
     foreach (var point in points)
      Console.WriteLine(planner.GetMethod("ToMoveCommand").Invoke(null, new object[] { point }));
     break;
    }
    return 0;
   }
   int moves=0,services=0,detours=0;var prepared=new List<string>();
   foreach(var line in File.ReadAllLines(args[5]))
   {
    var words=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);if(words.Length==0)continue;
    if(words[0]=="move"&&words.Length==6)
    {
     var to=new Position(byte.Parse(words[4]),byte.Parse(words[5]),N(words[1]),N(words[2]),N(words[3]));
     object[] check={before,to,new List<Position>{to},null};
     if(!(bool)planner.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,check))
     {
      object[] local={before,to,null,null,false,2f};
      if(!(bool)planner.GetMethod("TryBuildLocal",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,local))
       throw new InvalidOperationException($"Town move {moves+1} blocked with no local detour: ({before.X},{before.Y},{before.ZOffset})->({to.X},{to.Y},{to.ZOffset}); {local[3]}");
      var route=(List<Position>)local[2];object[] validate={before,to,route,null};
      if(!(bool)planner.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,validate))throw new InvalidOperationException("Town detour validation failed");
      prepared.AddRange(route.Select(p=>(string)planner.GetMethod("ToMoveCommand").Invoke(null,new object[]{p})));
      Console.WriteLine($"TOWN_DETOUR originalMove={moves+1};points={route.Count};from=({before.X},{before.Y});to=({to.X},{to.Y})");detours++;
     }
     else prepared.Add(line);
     before=to;moves++;
    }
    else if(words.Length==2&&new[]{"buy","store","repair"}.Contains(words[0]))
    {
     if(!Game.ReferenceManager.CharacterData.Values.Any(r=>r.CodeName==words[1]))throw new InvalidOperationException("Town NPC missing: "+words[1]);services++;prepared.Add(line);
    }
    else throw new InvalidOperationException("Unreviewed town command: "+words[0]);
   }
   if(args.Length>9)
   {
    var gate=Game.ReferenceManager.TeleportData.Single(t=>t.ID==uint.Parse(args[9])).GetPosition();
    object[] connect={before,gate,null,null,false,2f};
    if(!(bool)planner.GetMethod("TryBuildLocal",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,connect))throw new InvalidOperationException("Post-services gate approach blocked: "+connect[3]);
    object[] check={before,gate,(List<Position>)connect[2],null};
    if(!(bool)planner.GetMethod("Validate",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,check))throw new InvalidOperationException("Post-services gate connector validation failed");
    Console.WriteLine($"POST_SERVICES_CONNECTOR_PASS gate={args[9]};points={((List<Position>)connect[2]).Count}; native data only");
   }
   File.WriteAllLines(Path.Combine(args[3],"town-validated.rbs"),prepared);
   Console.WriteLine($"TOWN_SCRIPT_OFFLINE_PASS moves={moves};services={services};detours={detours};final=({before.X},{before.Y},{before.ZOffset}); no NPC transactions sent");return 0;
  }
  if(args.Length>4&&args[4]=="point22")
  {
   var a=new Position(-8360,-1280){ZOffset=216.10532f};
   var b=new Position(-8390,-1230){ZOffset=-65.514915f};
   if(args.Length>8)a=new Position(float.Parse(args[6],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[7],System.Globalization.CultureInfo.InvariantCulture)){ZOffset=float.Parse(args[8],System.Globalization.CultureInfo.InvariantCulture)};
   if(args.Length>11)b=new Position(float.Parse(args[9],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[10],System.Globalization.CultureInfo.InvariantCulture)){ZOffset=float.Parse(args[11],System.Globalization.CultureInfo.InvariantCulture)};
   var evidenceFiles=new List<object>();
   foreach(var name in new[]{@"navmesh\MapInfo.mfo",@"navmesh\Object.ifo"}.Concat(new ushort[]{22618,22617,22362,22361}.Select(id=>$@"navmesh\nv_{id:X4}.nvm")))
   {
    bool exists=Game.DataPk2.TryGetFile(name,out var file);
    if(!exists){evidenceFiles.Add(new{name,exists});continue;}
    using var stream=file.OpenRead().GetStream();
    string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    bool loaded=true; if(name.EndsWith(".nvm"))loaded=NavMeshManager.TryGetNavMeshTerrain((RID)Convert.ToUInt16(Path.GetFileNameWithoutExtension(name.Replace('\\','/')).Substring(3),16),out _);
    evidenceFiles.Add(new{name,exists,loaded,sha256=hash});
   }
   File.WriteAllText(Path.Combine(args[3],"native-files.json"),JsonSerializer.Serialize(evidenceFiles,new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine($"NAVMESH archive={Game.DataPk2.BasePath}; activeRegions={NavMeshManager.RegionManager.ActiveRegions}; nativeNvmFiles={Game.DataPk2.GetFiles(@"navmesh").Count(f=>f.Path.EndsWith(".nvm",StringComparison.OrdinalIgnoreCase))}; objectEntries={NavMeshManager.ObjectIndex.Count()}; diskExtractionRequired=False");
   object Describe(Position p)
   {
    // Read-only diagnosis: a missing or disabled terrain is evidence, not a reason to
    // dereference null. Every field is nullable so the probe can report it.
    p.TryGetNavMeshTransform(out var t);
    bool enabled=NavMeshManager.RegionManager.IsEnabled((RID)p.Region.Id);
    bool present=Game.DataPk2!=null&&Game.DataPk2.FileExists($@"navmesh\nv_{p.Region.Id:X4}.nvm");
    bool loaded=NavMeshManager.TryGetNavMeshTerrain((RID)p.Region.Id,out var terrain);
    var v=new System.Numerics.Vector3(p.XOffset,0,p.YOffset);
    bool ground=terrain!=null&&terrain.TryFindHeight(ref v);
    int tileX=(int)(p.XOffset/20),tileZ=(int)(p.YOffset/20);
    bool? cellBlocked=null;string tileFlag=null;int? tileCell=null;bool? tileInRange=null;
    if(terrain!=null)
    {
     tileInRange=tileX>=0&&tileX<FunSro.NavMeshApi.Terrain.NavMeshTerrain.TILES_X&&tileZ>=0&&tileZ<FunSro.NavMeshApi.Terrain.NavMeshTerrain.TILES_Z;
     if(tileInRange==true)
     {
      var tile=terrain.GetTile(tileX,tileZ);
      tileFlag=tile.Flag.ToString();tileCell=tile.CellIndex;
      if(tile.CellIndex>=0&&tile.CellIndex<terrain.Cells.Count)
       cellBlocked=(terrain.Cells[tile.CellIndex] as FunSro.NavMeshApi.Cells.NavMeshCellQuad)?.IsBlocked;
     }
    }
    return new{x=p.X,y=p.Y,inputHeight=p.ZOffset,regionEnabled=enabled,nvmFilePresent=present,nvmLoaded=loaded,cell=t?.Cell?.ToString(),instance=t?.Instance?.ToString(),resolvedHeight=t?.Offset.Y,terrainHeight=ground?(float?)v.Y:null,tileX,tileZ,tileInRange,tileFlag,tileCell,cellBlocked};
   }
   var samples=new List<object>();var prior=a;bool all=true;
   for(int i=1;i<=10;i++)
   {float f=i/10f;var p=new Position(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f){ZOffset=a.ZOffset+(b.ZOffset-a.ZOffset)*f};bool ra=prior.TryGetNavMeshTransform(out var src);bool rb=p.TryGetNavMeshTransform(out var dst);NavMeshRaycastHit hit=null;bool clear=ra&&rb&&NavMeshManager.Raycast(new(src),new(dst),NavMeshRaycastType.Move,out hit);all&=clear;samples.Add(new{i,clear,from=Describe(prior),to=Describe(p),hit=hit?.ToString()});prior=p;}
   a.TryGetNavMeshTransform(out var sa);b.TryGetNavMeshTransform(out var sb);bool direct=NavMeshManager.Raycast(new(sa),new(sb),NavMeshRaycastType.Move,out var directHit);
   var plannerType=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   var sight=plannerType.GetMethod("HasLineOfSight",BindingFlags.Static|BindingFlags.NonPublic);
   bool plannerDirect=(bool)sight.Invoke(null,new object[]{a,b});
   object[] local={a,b,null,null,false,10f};bool detour=(bool)plannerType.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,local);
   var route=local[2] as List<Position>;
   bool validated=false,reverseValidated=false;
   if(detour)
   {
    object[] check={a,b,route,null};validated=(bool)plannerType.GetMethod("Validate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,check);
    var reverse=new List<Position>(route);reverse.Insert(0,a);reverse.Reverse();reverse.RemoveAt(0);
    object[] back={b,a,reverse,null};reverseValidated=(bool)plannerType.GetMethod("Validate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,back);
   }
   File.WriteAllText(Path.Combine(args[3],"point22-route.json"),JsonSerializer.Serialize(new{plannerDirect,detour,error=local[3],waypoints=route?.Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset,region=p.Region.Id})},new JsonSerializerOptions{WriteIndented=true}));
   if(args.Length>5&&args[5]=="fixed"&&(plannerDirect||!detour||!validated||!reverseValidated))throw new InvalidOperationException("Blocked native tile must be refused and a complete validated local detour must exist in both directions");
   Console.WriteLine($"POINT22_REGRESSION directRejected={!plannerDirect}; detour={detour}; validated={validated}; reverseValidated={reverseValidated}");
   if(detour)File.WriteAllLines(Path.Combine(args[3],"point22-validated.rbs"),route.Select(p=>(string)plannerType.GetMethod("ToMoveCommand").Invoke(null,new object[]{p})));
   File.WriteAllText(Path.Combine(args[3],"point22.json"),JsonSerializer.Serialize(new{direct,allSubsegmentsClear=all,source=Describe(a),target=Describe(b),directHit=directHit?.ToString(),samples},new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine($"POINT22 direct={direct}; allSubsegmentsClear={all}; read-only, no live send");return 0;
  }
  if(args.Length>4&&(args[4]=="world-route"||args[4]=="field-to-city"||args[4]=="field-walking-only"))
  {
   var routeAssembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
   var routePlanner=routeAssembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationPlanner",true);
   var routeValidator=routeAssembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   float Number(string text)=>float.Parse(text,System.Globalization.CultureInfo.InvariantCulture);
   if(args.Length>6&&args.Length<10)
    throw new InvalidOperationException("Explicit source X/Y requires source height or the diagnostic-only 'terrain' argument; zero height is not an observed player position.");
   var routeSource=args.Length>6?new Position(Number(args[5]),Number(args[6])):Game.ReferenceManager.TeleportData.Single(t=>t.ID==248).GetPosition();
   string heightEvidence="unspecified-zero (not a live position snapshot)";
   if(args.Length>9)
   {
    if(args[9]=="terrain")
    {
     if(!NavMeshManager.TryGetNavMeshTerrain((RID)routeSource.Region.Id,out var terrain))throw new InvalidOperationException("Native terrain missing");
     var terrainPoint=new System.Numerics.Vector3(routeSource.XOffset,0,routeSource.YOffset);
     if(!terrain.TryFindHeight(ref terrainPoint))throw new InvalidOperationException("Native terrain height missing");
     routeSource.ZOffset=terrainPoint.Y; heightEvidence="native terrain surface; NOT observed player height";
    }
    else {routeSource.ZOffset=Number(args[9]);heightEvidence="explicit source height; provenance must accompany evidence";}
   }
   Console.WriteLine($"SOURCE_HEIGHT {routeSource.ZOffset}; evidence={heightEvidence}");
   var routeGoal=args.Length>8?new Position(Number(args[7]),Number(args[8])):new Position(-10362.5f,-3448.5f);
   int feeBudget=args.Length>10?int.Parse(args[10],System.Globalization.CultureInfo.InvariantCulture):0;
   if(feeBudget<0)throw new ArgumentException("Negative test teleport budget");
   Console.WriteLine($"TEST_NPC_BUDGET {feeBudget}; Offline only; no spending");
   var continuation=routePlanner.GetMethod("TryPlanRemaining",BindingFlags.Static|BindingFlags.NonPublic);
   if(continuation!=null)
   {
    object[] bounded={new Position(float.NaN,0),routeGoal,true,feeBudget,null,null,8,new HashSet<(int,int)>()};
    if((bool)continuation.Invoke(null,bounded)||bounded[4]!=null||!((string)bounded[5]).Contains("transition limit"))
     throw new InvalidOperationException("Continuation must reject exhausted native transition bound");
    Console.WriteLine("PASS Continuation transition limit enforced without NPC submission");
   }
   object[] routeCall={routeSource,routeGoal,args[4]!="field-walking-only",feeBudget,null,null};var routeWatch=System.Diagnostics.Stopwatch.StartNew();
   bool routeValid=(bool)routePlanner.GetMethod("TryPlan",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,routeCall);
   if(!routeValid)
   {
    // Diagnose the actual failed approach with the existing local planner only.
    // These read-only results never authorize a partial live route.
    var gate=Game.ReferenceManager.TeleportData.Single(t=>t.ID==253).GetPosition();
    var diagnostics=new List<object>();
    foreach(float grid in new[]{10f,5f,2f})
    {
     object[] local={routeSource,gate,null,null,false,grid};
     bool valid=(bool)routeValidator.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,local);
     diagnostics.Add(new{grid,valid,error=local[3],points=(local[2] as List<Position>)?.Count});
    }
    object firstCollision=null;
    var exits=new List<object>();
    foreach(var offset in new[]{(-1f,0f),(1f,0f),(0f,-1f),(0f,1f),(0f,2f),(0f,5f),(0f,10f),(-5f,-5f),(5f,5f)})
    {
     var target=new Position(routeSource.X+offset.Item1,routeSource.Y+offset.Item2);
     bool startResolved=routeSource.TryGetNavMeshTransform(out var start);
     bool resolved=target.TryGetNavMeshTransform(out var end)&&startResolved;
     NavMeshRaycastHit exitHit=null;
     bool clear=resolved&&NavMeshManager.Raycast(new(start),new(end),NavMeshRaycastType.Move,out exitHit);
     exits.Add(new{dx=offset.Item1,dy=offset.Item2,resolved,clear,startCell=start?.Cell?.ToString(),endCell=end?.Cell?.ToString(),hit=exitHit?.ToString(),hitInstance=exitHit?.Instance?.ToString()});
    }
    object[] recordedConnector={routeSource,new Position(-8275.2f,-2601.2f),null,null,false,10f};
    bool recordedConnectorValid=(bool)routeValidator.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,recordedConnector);
    var fineConnectors=new List<object>();
    foreach(float grid in new[]{1f,.5f})
    {
     object[] fine={routeSource,new Position(-8275.2f,-2601.2f),null,null,false,grid};
     bool valid=(bool)routeValidator.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,fine);
     fineConnectors.Add(new{grid,valid,error=fine[3],points=(fine[2] as List<Position>)?.Count});
    }
    if(routeSource.TryGetNavMeshTransform(out var sourceTransform)&&gate.TryGetNavMeshTransform(out var gateTransform))
    {
     bool direct=NavMeshManager.Raycast(new(sourceTransform),new(gateTransform),NavMeshRaycastType.Move,out var hit);
     firstCollision=new{direct,sourceHeight=sourceTransform.Offset.Y,sourceCell=sourceTransform.Cell?.ToString(),
      hitRegion=hit==null?(ushort?)null:(ushort)hit.Region,hitX=hit?.Position.X,hitY=hit?.Position.Z,
      instance=hit?.Instance?.ToString(),edge=hit?.Edge?.Index,cell=hit?.Cell?.ToString()};
    }
    File.WriteAllText(Path.Combine(args[3],"failed-approach.json"),JsonSerializer.Serialize(new{error=routeCall[5],diagnostics,firstCollision,exits,recordedConnectorValid,recordedConnectorError=recordedConnector[3],fineConnectors},new JsonSerializerOptions{WriteIndented=true}));
    throw new InvalidOperationException("Complete route unavailable: "+routeCall[5]);
   }
   var routeSteps=(IEnumerable)routeCall[4].GetType().GetProperty("Steps").GetValue(routeCall[4]);
   var geometry=new List<object>();int checkedWalks=0,checkedGates=0;long totalFee=0;var gatesSeen=new HashSet<(int,int)>();
   foreach(var step in routeSteps)
   {
    var type=step.GetType();var kind=(string)type.GetProperty("Kind").GetValue(step);
    var from=(Position)type.GetProperty("From").GetValue(step);var to=(Position)type.GetProperty("To").GetValue(step);
    var points=(List<Position>)type.GetProperty("Waypoints").GetValue(step);
    var link=(FunSro.Core.Client.ReferenceObjects.RefTeleportLink)type.GetProperty("Teleport").GetValue(step);
    if(kind=="walk")
    {object[] validate={from,to,points,null};if(!(bool)routeValidator.GetMethod("Validate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,validate))throw new InvalidOperationException("Walk validation failed: "+validate[3]);checkedWalks++;}
    else if(kind=="teleport"&&link?.Owner?.Character!=null&&Game.ReferenceManager.TeleportLinks.Contains(link)&&link.Fee>=0&&link.Fee<=feeBudget)
    {if(!gatesSeen.Add((link.OwnerTeleport,link.TargetTeleport))||++checkedGates>8||(totalFee+=link.Fee)>feeBudget)throw new InvalidOperationException("Duplicate gate, transition count or cumulative fee violation");}
    else throw new InvalidOperationException("Unverified route stage");
    geometry.Add(new{kind,from=new{region=from.Region.Id,x=from.X,y=from.Y,z=from.ZOffset},to=new{region=to.Region.Id,x=to.X,y=to.Y,z=to.ZOffset},npc=link?.Owner?.Character?.CodeName,sourceGate=link?.OwnerTeleport,destinationGate=link?.TargetTeleport,
      waypoints=points?.Select(p=>new{region=p.Region.Id,x=p.X,y=p.Y,z=p.ZOffset})});
   }
   if(checkedWalks==0||(checkedGates==0&&args[4]=="world-route"))throw new InvalidOperationException("Expected verified route stages");
   File.WriteAllText(Path.Combine(args[3],"full-route-geometry.json"),JsonSerializer.Serialize(new{elapsedMs=routeWatch.ElapsedMilliseconds,checkedWalks,checkedGates,heightEvidence,reverseUsed=false,geometry},new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine($"WORLD_ROUTE_OFFLINE_PASS walks={checkedWalks}; gates={checkedGates}; elapsedMs={routeWatch.ElapsedMilliseconds}; no live sends");return 0;
  }
  if(args.Length>4&&args[4]=="optional-teleports")
  {
   const string path=@"server_dep\silkroad\textdata\refoptionalteleport.txt";
   if(!Game.MediaPk2.TryGetFile(path,out var file))throw new InvalidOperationException("Native optional teleport table missing");
   var text=file.ReadAllText();
   File.WriteAllText(Path.Combine(args[3],"refoptionalteleport-native.txt"),text);
   var optionalRows=text.Split('\n').Select(l=>l.TrimEnd('\r').Split('\t')).Where(c=>c.Length>=19&&c[0]=="1").ToArray();
   int optionalChecks=0;
   void OptionalCheck(bool ok,string label){if(!ok)throw new InvalidOperationException(label);optionalChecks++;Console.WriteLine("PASS "+label);}
   foreach(var c in optionalRows)
   {
    var loaded=Game.ReferenceManager.OptionalTeleports[int.Parse(c[1])];
    float Number(int index)=>float.Parse(c[index],System.Globalization.CultureInfo.InvariantCulture);
    OptionalCheck(loaded.Pos_X==Number(5)&&loaded.Pos_Z==Number(6)&&loaded.Pos_Y==Number(7)
      &&loaded.WorldID==ushort.Parse(c[8])&&loaded.ZoneName128==c[3]&&loaded.LevelMin==ushort.Parse(c[11])&&loaded.LevelMax==ushort.Parse(c[12]),"Native optional row fields/axes "+c[1]);
   }
   var baghdad=Game.ReferenceManager.OptionalTeleports[43];var gate=Game.ReferenceManager.TeleportData.Single(t=>t.ID==248);
   OptionalCheck(baghdad.Region.Id==gate.GenRegionID&&baghdad.Pos_X==gate.GenPos_X&&baghdad.Pos_Y==gate.GenPos_Y&&baghdad.Pos_Z==gate.GenPos_Z,"Independent native Baghdad gate confirms local units and altitude mapping");
   bool ParseOptional(string[] c)=>new FunSro.Core.Client.ReferenceObjects.RefOptionalTeleport().Load(new FunSro.Core.Client.ReferenceParser(string.Join('\t',c)));
   var optionalInvalid=(string[])optionalRows[0].Clone();optionalInvalid[5]="NaN";OptionalCheck(!ParseOptional(optionalInvalid),"Nonfinite destination rejected");
   optionalInvalid=(string[])optionalRows[0].Clone();optionalInvalid[0]="0";OptionalCheck(!ParseOptional(optionalInvalid),"Disabled destination rejected");
   optionalInvalid=(string[])optionalRows[0].Clone();optionalInvalid[4]="optionalInvalid";OptionalCheck(!ParseOptional(optionalInvalid),"Malformed region rejected");
   OptionalCheck(!ParseOptional(optionalRows[0].Take(5).ToArray()),"Truncated row cannot fabricate zero coordinates");
   OptionalCheck(Game.ReferenceManager.OptionalTeleports[30].Region.Id==32769,"Signed dungeon region retained; not converted into outdoor route");
   var teleportAssembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
   var localPathfinder=teleportAssembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
   var legs=new List<object>();
   var kark=Game.ReferenceManager.TeleportData.Single(t=>t.ID==253);var mong=Game.ReferenceManager.TeleportData.Single(t=>t.ID==254);
   foreach(var leg in new[]{("BaghdadToKarkGate",gate.GetPosition(),kark.GetPosition()),("MongGateToPhantom",mong.GetPosition(),new Position(-10362.5f,-3448.5f))})
   {
    object[] call={leg.Item2,leg.Item3,null,null,false,10f};var watch=System.Diagnostics.Stopwatch.StartNew();
    bool valid=(bool)localPathfinder.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,call);
    legs.Add(new{name=leg.Item1,from=new{region=leg.Item2.Region.Id,x=leg.Item2.X,y=leg.Item2.Y},to=new{region=leg.Item3.Region.Id,x=leg.Item3.X,y=leg.Item3.Y},valid,error=call[3],points=(call[2] as List<Position>)?.Count,elapsedMs=watch.ElapsedMilliseconds});
    Console.WriteLine($"NEW_GATE_LEG {leg.Item1}: {valid}; {call[3]}");
   }
   File.WriteAllText(Path.Combine(args[3],"kark-mong-approaches.json"),JsonSerializer.Serialize(legs,new JsonSerializerOptions{WriteIndented=true}));
   var planner=teleportAssembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationPlanner",true);
   object[] fullCall={gate.GetPosition(),new Position(-10362.5f,-3448.5f),true,0,null,null};
   bool fullAccepted=(bool)planner.GetMethod("TryPlan",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,fullCall);
   OptionalCheck(fullAccepted,"Complete Baghdad to Phantom plan uses native gate with zero fee budget: "+fullCall[5]);
   var fullSteps=(IEnumerable)fullCall[4].GetType().GetProperty("Steps").GetValue(fullCall[4]);
   var fullSummary=new List<object>();bool containsNativeGate=false;
   foreach(var step in fullSteps)
   {
    var type=step.GetType();var link=(FunSro.Core.Client.ReferenceObjects.RefTeleportLink)type.GetProperty("Teleport").GetValue(step);
    var from=(Position)type.GetProperty("From").GetValue(step);var to=(Position)type.GetProperty("To").GetValue(step);
    containsNativeGate|=link?.OwnerTeleport==253&&link.TargetTeleport==254;
    fullSummary.Add(new{kind=type.GetProperty("Kind").GetValue(step),fromRegion=from.Region.Id,toRegion=to.Region.Id,ownerGate=link?.OwnerTeleport,targetGate=link?.TargetTeleport,points=(type.GetProperty("Waypoints").GetValue(step) as List<Position>)?.Count});
   }
   OptionalCheck(containsNativeGate,"Full plan selects actual Kark/Mong native link, never OptionalTeleport/Reverse");
   File.WriteAllText(Path.Combine(args[3],"baghdad-phantom-complete-plan.json"),JsonSerializer.Serialize(fullSummary,new JsonSerializerOptions{WriteIndented=true}));
   File.WriteAllText(Path.Combine(args[3],"optional-teleport-rows.json"),JsonSerializer.Serialize(optionalRows,new JsonSerializerOptions{WriteIndented=true}));
   File.WriteAllText(Path.Combine(args[3],"native-gates.json"),JsonSerializer.Serialize(new{
    gates=Game.ReferenceManager.TeleportData.Select(t=>new{t.ID,t.CodeName,t.AssocRefObjId,npc=t.Character?.CodeName,t.GenRegionID,t.GenPos_X,t.GenPos_Y,t.GenPos_Z}),
    links=Game.ReferenceManager.TeleportLinks.Select(t=>new{t.OwnerTeleport,t.TargetTeleport,t.Fee,t.Restrict1,t.Data1_1,t.Data1_2,t.Restrict2,t.Data2_1,t.Data2_2,t.Restrict3,t.Restrict4,t.Restrict5})
   },new JsonSerializerOptions{WriteIndented=true}));
   Console.WriteLine($"OPTIONAL_TELEPORT_NATIVE_READ_ONLY rows={optionalRows.Length}; checks={optionalChecks}; no live send");return 0;
  }
  var assembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
  var graph=assembly.GetType("FunSro.Training.Bundle.Loop.NativeRegionGraph",true);
  graph.GetMethod("EnsureLoaded",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
  var topology=(IDictionary)graph.GetField("_graph",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
  if(args.Length>4&&args[4]=="19026")return Region19026(args,assembly,topology);
  var source=new Position(-8521,-768.5f);var rows=new List<object>();
  source.TryGetNavMeshTransform(out var origin);
  NavMeshManager.TryGetNavMeshTerrain(origin.Region,out var originMesh);
  var measuredHeight=origin.Offset;bool heightFound=originMesh.TryFindHeight(ref measuredHeight);
  int checks=0;
  void Check(bool valid,string label){if(!valid)throw new InvalidOperationException(label);checks++;Console.WriteLine("PASS "+label);}
  Check(heightFound,"Native source height exists");
  Check(Math.Abs(measuredHeight.Y)>1,"Fixture has nonzero terrain height and detects Release zero-height regression");
  Check(origin.Instance==null&&Math.Abs(origin.Offset.Y-measuredHeight.Y)<.001f,"Release transform resolves actual terrain height");
  var wrongHeight=origin.Offset;wrongHeight.Y=12345;
  Check(originMesh.ResolveCellAndHeight(ref wrongHeight)!=null&&Math.Abs(wrongHeight.Y-measuredHeight.Y)<.001f,"Terrain resolution replaces arbitrary input height");
  var invalid=origin.Offset;invalid.X=-1;
  Check(originMesh.ResolveCellAndHeight(ref invalid)==null,"Negative local coordinate rejected");
  invalid=origin.Offset;invalid.X=1920;
  Check(originMesh.ResolveCellAndHeight(ref invalid)==null,"Local region boundary requires normalization");
  var neighbours=new List<object>();
  foreach(int dx in new[]{-1,0,1})foreach(int dy in new[]{-1,0,1})
  {
   var point=new Position(-8520+dx*10,-770+dy*10);bool resolved=point.TryGetNavMeshTransform(out var transform);
   NavMeshRaycastHit hit=null;bool clear=resolved&&NavMeshManager.Raycast(new(origin),new(transform),NavMeshRaycastType.Move,out hit);
   neighbours.Add(new{x=point.X,y=point.Y,resolved,clear,cell=transform?.Cell?.ToString(),instance=transform?.Instance?.ToString(),hit=hit?.ToString(),edge=hit?.Edge?.ToString(),position=hit?.Position.ToString()});
  }
  File.WriteAllText(Path.Combine(args[3],"source-neighbours.json"),JsonSerializer.Serialize(new{source=origin.ToString(),heightFound,terrainHeight=measuredHeight.Y,resolvedHeight=origin.Offset.Y,neighbours},new JsonSerializerOptions{WriteIndented=true}));
  foreach(ushort region in new ushort[]{22362,22106})
  {
   NavMeshManager.TryGetNavMeshTerrain((RID)region,out var mesh);
   if(Game.DataPk2.TryGetFile($@"navmesh\nv_{region:X4}.nvm",out var file))
   {using var stream=file.OpenRead().GetStream();File.WriteAllText(Path.Combine(args[3],$"nv_{region:X4}.sha256"),Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)));}
   foreach(var portal in (IEnumerable)topology[region])
   {
    var t=portal.GetType();ushort target=(ushort)t.GetProperty("To").GetValue(portal);
    var before=(Position)t.GetProperty("Before").GetValue(portal);var after=(Position)t.GetProperty("After").GetValue(portal);
    bool a=before.TryGetNavMeshTransform(out var ta),b=after.TryGetNavMeshTransform(out var tb);
    NavMeshRaycastHit crossingHit=null;
    bool ray=a&&b&&NavMeshManager.Raycast(new(ta),new(tb),NavMeshRaycastType.Move,out crossingHit);
    bool start=source.TryGetNavMeshTransform(out var ts);
    bool approach=start&&a&&NavMeshManager.Raycast(new(ts),new(ta),NavMeshRaycastType.Move,out _);
    rows.Add(new{sourceRegion=region,targetRegion=target,before=new{worldX=before.X,worldY=before.Y,localX=before.XOffset,localY=before.YOffset},after=new{worldX=after.X,worldY=after.Y},departureResolved=a,arrivalResolved=b,departureCell=ta?.Cell?.ToString(),arrivalCell=tb?.Cell?.ToString(),heightBefore=ta?.Offset.Y,heightAfter=tb?.Offset.Y,crossingRay=ray,crossingHit=crossingHit?.ToString(),reason=!a?"Departure unresolved":!b?"Arrival unresolved":!ray?"Native Move Raycast blocked":"Crossing valid; local approach still required",directApproachRay=approach,provenance=$"native nv_{region:X4}.nvm reciprocal border",type="WalkableBorderCandidate",validation=ray?"CrossingOnlyValidated":"InvalidCrossing"});
   }
   var raw=mesh.GlobalEdges.Select(e=>new{index=e.Index,source=e.SrcMeshIndex,target=e.DstMeshIndex,flags=e.Flag.ToString(),connectionType=(e.Flag&FunSro.NavMeshApi.Edges.NavMeshEdgeFlag.Blocked)==FunSro.NavMeshApi.Edges.NavMeshEdgeFlag.Blocked?"InvalidConnection":(e.Flag&FunSro.NavMeshApi.Edges.NavMeshEdgeFlag.Blocked)!=0?"OneWayConnection":"WalkableBorderCandidate",sourceCell=e.SrcCellIndex,targetCell=e.DstCellIndex,x1=e.Line.Min.X,y1=e.Line.Min.Z,x2=e.Line.Max.X,y2=e.Line.Max.Z});
   File.WriteAllText(Path.Combine(args[3],$"native-edges-{region}.json"),JsonSerializer.Serialize(raw,new JsonSerializerOptions{WriteIndented=true}));
  }
  File.WriteAllText(Path.Combine(args[3],"border-evidence.json"),JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));
  var surfaces=new List<object>();int mismatches=0;
  foreach(var inputHeight in new[]{0f,-236.58542f,-433.28073f})
  for(int i=0;i<=40;i++)
  {
   var p=new Position(-8500-i,-940+i*.25f){ZOffset=inputHeight};
   p.TryGetNavMeshTransform(out var actual);
   NavMeshManager.TryGetNavMeshTerrain((RID)p.Region.Id,out var terrain);
   var input=new System.Numerics.Vector3(p.XOffset,inputHeight,p.YOffset);var ground=input;
   var quad=terrain.ResolveCellAndHeight(ref ground) as FunSro.NavMeshApi.Cells.NavMeshCellQuad;
   if(quad==null)continue;
   float nearest=Math.Abs(ground.Y-inputHeight),expectedHeight=ground.Y;NavMeshInst expectedInstance=null;
   var candidates=new List<object>();
   foreach(var instance in quad.Instances)
   {
    var fresh=input;if(!instance.TryGetNavMeshCell(ref fresh,out var cell))continue;
    float distance=Math.Abs(fresh.Y-inputHeight);candidates.Add(new{instance=instance.ToString(),height=fresh.Y,distance});
    if(distance<nearest){nearest=distance;expectedHeight=fresh.Y;expectedInstance=instance;}
   }
   bool mismatch=actual.Instance!=expectedInstance||Math.Abs(actual.Offset.Y-expectedHeight)>.01f;
   if(mismatch)mismatches++;
   surfaces.Add(new{x=p.X,y=p.Y,inputHeight,actual=actual.ToString(),expectedInstance=expectedInstance?.ToString(),expectedHeight,mismatch,candidates});
  }
  File.WriteAllText(Path.Combine(args[3],"surface-selection.json"),JsonSerializer.Serialize(new{mismatches,samples=surfaces},new JsonSerializerOptions{WriteIndented=true}));
  Console.WriteLine($"SURFACE_SELECTION mismatches={mismatches}; samples={surfaces.Count}");
  var segmentEvidence=new List<object>();
  foreach(var pair in new[]{(new Position(-8500,-940),new Position(-8540,-930)),(new Position(-8540,-930),new Position(-8570,-970)),(new Position(-8543.7f,-936.6f),new Position(-8540,-930)),(new Position(-8460,-1000),new Position(-8390,-1020)),(new Position(-8447.9f,-1003.4571f),new Position(-8390,-1020))})
  {
   pair.Item1.TryGetNavMeshTransform(out var a);pair.Item2.TryGetNavMeshTransform(out var b);
   bool clear=NavMeshManager.Raycast(new(a),new(b),NavMeshRaycastType.Move,out var hit);
   NavMeshManager.TryGetNavMeshTerrain(a.Region,out var terrain);
   var target=b.Offset;target.X+=(b.Region.X-a.Region.X)*1920;target.Z+=(b.Region.Z-a.Region.Z)*1920;
   var line=new LineF(a.Offset,target);var intersections=new List<object>();
   foreach(var instance in terrain.Instances)
   {
    var local=instance.WorldToLocal.MultiplyLine(line);
    foreach(var edge in instance.NavMeshObj.GlobalEdges)
    {
     if(!edge.Intersects(local,out var at))continue;
     intersections.Add(new{instance=instance.ToString(),edge=edge.Index,flags=edge.Flag.ToString(),railing=edge.IsRailing,blocked=edge.IsBlocked,sourceCellContains=(a.Cell as FunSro.NavMeshApi.Cells.NavMeshCellQuad)?.Instances.Contains(instance),position=at.ToString()});
    }
   }
   segmentEvidence.Add(new{from=a.ToString(),to=b.ToString(),clear,hit=hit?.ToString(),intersections});
  }
  File.WriteAllText(Path.Combine(args[3],"building-segments.json"),JsonSerializer.Serialize(segmentEvidence,new JsonSerializerOptions{WriteIndented=true}));
  var pathfinder=assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
  var endpoint=pathfinder.GetMethod("TryResolveEndpoint",BindingFlags.Static|BindingFlags.NonPublic);
  var normalizedEvidence=new List<object>();
  foreach(float h in new[]{-433.28073f,-433.12756f,-236.58542f})
  {
   var p=new Position(-8543.7f,-936.6f){ZOffset=h};p.TryGetNavMeshTransform(out var direct);
   object[] call={p,"Recorded Baghdad stop",null,null};bool ok=(bool)endpoint.Invoke(null,call);var resolved=(Position)call[2];resolved.TryGetNavMeshTransform(out var through);
   normalizedEvidence.Add(new{inputHeight=h,ok,direct=direct.ToString(),adapter=through.ToString(),heightDifference=through.Offset.Y-direct.Offset.Y,sameInstance=through.Instance==direct.Instance});
   Check(ok&&through.Instance==direct.Instance&&Math.Abs(through.Offset.Y-direct.Offset.Y)<.001f,"Normalization retains native surface for supplied height "+h);
  }
  File.WriteAllText(Path.Combine(args[3],"height-normalization.json"),JsonSerializer.Serialize(normalizedEvidence,new JsonSerializerOptions{WriteIndented=true}));
  new Position(-8460,-1000).TryGetNavMeshTransform(out var traceSource);
  new Position(-8390,-1020).TryGetNavMeshTransform(out var traceGoal);
  var trace=new List<object>();
  for(int step=0;step<8;step++)
  {
   if(traceGoal.Region!=traceSource.Region){var offset=traceGoal.Offset;offset.X+=(traceGoal.Region.X-traceSource.Region.X)*1920;offset.Z+=(traceGoal.Region.Z-traceSource.Region.Z)*1920;traceGoal.Offset=offset;traceGoal.Region=traceSource.Region;}
   var before=traceSource.ToString();var mesh=traceSource.Instance==null?traceSource.NavMesh:traceSource.Instance.Parent;
   var result=mesh.Raycast(traceSource,traceGoal,NavMeshRaycastType.Move,out var hit);
   trace.Add(new{step,before,after=traceSource.ToString(),goal=traceGoal.ToString(),result=result.ToString(),hit=hit?.ToString()});
   if(result!=NavMeshRaycastResult.Transition)break;
  }
  File.WriteAllText(Path.Combine(args[3],"crossing-trace.json"),JsonSerializer.Serialize(trace,new JsonSerializerOptions{WriteIndented=true}));
  new Position(-8460,-1000).TryGetNavMeshTransform(out var crossStart);
  new Position(-8390,-1020).TryGetNavMeshTransform(out var crossEnd);
  Check(!NavMeshManager.Raycast(crossStart,crossEnd,NavMeshRaycastType.Move,out var blockedHit),"Recorded cross-region ray rejects actual destination-region obstacle");
  Check(blockedHit?.Edge!=null,"Cross-region rejection retains native collision evidence");
  new Position(-8447.9f,-1003.4571f).TryGetNavMeshTransform(out var afterBorder);
  new Position(-8390,-1020).TryGetNavMeshTransform(out var pillarGoal);
  Check(!NavMeshManager.Raycast(afterBorder,pillarGoal,NavMeshRaycastType.Move,out var pillarHit)&&pillarHit?.Instance?.NavMeshObj.Name=="Bagh_terrace_pillar01","Destination-region ray detects native terrace pillar");
  var blockedSource=new Position(-9993,-3264.5f);blockedSource.TryGetNavMeshTransform(out var bs);
  var blockedNeighbours=new List<object>();
  foreach(float dx in new[]{-10f,-2f,0f,2f,10f})foreach(float dy in new[]{-10f,-2f,0f,2f,10f})
  {
   if(dx==0&&dy==0)continue;
   var p=new Position(blockedSource.X+dx,blockedSource.Y+dy){ZOffset=bs.Offset.Y};bool resolved=p.TryGetNavMeshTransform(out var bt);NavMeshRaycastHit bh=null;
   bool clear=resolved&&NavMeshManager.Raycast(new(bs),new(bt),NavMeshRaycastType.Move,out bh);
   blockedNeighbours.Add(new{dx,dy,resolved,target=bt?.ToString(),clear,hit=bh?.ToString(),position=bh?.Position.ToString(),edge=bh?.Edge?.Flag.ToString()});
  }
  File.WriteAllText(Path.Combine(args[3],"failed-source-rays.json"),JsonSerializer.Serialize(new{source=bs.ToString(),blockedNeighbours},new JsonSerializerOptions{WriteIndented=true}));
  NavMeshManager.TryGetNavMeshTerrain(bs.Region,out var stuckMesh);
  var cells=stuckMesh.Cells.Select(c=>new{index=c.Index,rect=c.RectangleF.ToString(),blocked=c.IsBlocked,edges=c.Edges.Select(e=>new{index=e.Index,flag=e.Flag.ToString(),src=e.SrcCellIndex,dst=e.DstCellIndex,srcMesh=(e as FunSro.NavMeshApi.Edges.NavMeshEdgeGlobal)?.SrcMeshIndex,dstMesh=(e as FunSro.NavMeshApi.Edges.NavMeshEdgeGlobal)?.DstMeshIndex,line=e.Line.ToString(),hasNeighbour=e.HasNeighbour}).ToArray()});
  File.WriteAllText(Path.Combine(args[3],"failed-region-cells.json"),JsonSerializer.Serialize(cells,new JsonSerializerOptions{WriteIndented=true}));
  var connectorTrials=new List<object>();
  foreach(float grid in new[]{10f,5f,2f})
  {
   object[] local={new Position(-9993,-3264.5f),new Position(-10175.5f,-3432),null,null,false,grid};
   var sw=System.Diagnostics.Stopwatch.StartNew();bool ok=(bool)pathfinder.GetMethod("TryBuildLocal",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,local);
   connectorTrials.Add(new{grid,valid=ok,error=local[3],elapsed=sw.ElapsedMilliseconds,points=(local[2] as List<Position>)?.Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset}).ToArray()});
   File.WriteAllText(Path.Combine(args[3],"connector-trials.json"),JsonSerializer.Serialize(connectorTrials,new JsonSerializerOptions{WriteIndented=true}));
  }
  var attempts=new List<object>();
  foreach(var pair in new[]{(new Position(-8460,-1000),new Position(-8390,-1020)),(new Position(-8414.5f,-1013),new Position(-8390,-1020)),(new Position(-9993,-3264.5f),new Position(-10176.5f,-3432)),(new Position(-10175.5f,-3432),new Position(-10176.5f,-3432))})
  {
   object[] call={pair.Item1,pair.Item2,null,null};bool ok=(bool)pathfinder.GetMethod("TryBuild",BindingFlags.Static|BindingFlags.Public).Invoke(null,call);
   var points=call[2] as List<Position>;
   attempts.Add(new{from=new{x=pair.Item1.X,y=pair.Item1.Y},to=new{x=pair.Item2.X,y=pair.Item2.Y},valid=ok,error=call[3],points=points?.Select(p=>new{x=p.X,y=p.Y,z=p.ZOffset,region=p.Region.Id}).ToArray()});
  }
  File.WriteAllText(Path.Combine(args[3],"short-replan.json"),JsonSerializer.Serialize(attempts,new JsonSerializerOptions{WriteIndented=true}));
  Console.WriteLine($"LINK_EVIDENCE checks={checks}/{checks}; portals={rows.Count}; no movement sent");return 0;
 }
}





