using System;
using System.IO;
using System.Reflection;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Mathematics;
namespace InstanceProbe;
internal static class NavigationDiagnosisProbe
{
 public static int Run(string[] args)
 {
  ShopReferenceProbe.Run(args);
  var type=Assembly.LoadFrom(Path.Combine(args[2], "Data", "Bots", "FunSro.Training.dll")).GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
  int checks=0;
  void Check(bool ok,string name) {if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);checks++;}
  var target=new Position(-10362.5f,-3448.5f);
  Check(target.Region.Id==19025,"TheOnly world coordinates map to saved region 19025");
  Check(Math.Abs(target.X+10362.5)<.01 && Math.Abs(target.Y+3448.5)<.01,"Negative-coordinate round trip preserves actual target");
  Check(default(Position).X==0&&default(Position).Y==0,"Uninitialized position sentinel preserved");
  foreach(ushort region in new ushort[]{19025,24488,23687,26265})
  {
   var boundary=new Position((Region)region,0,0,0);
   Check(boundary.X==(((Region)region).X-135)*192&&boundary.Y==(((Region)region).Y-92)*192,"Zero local offset preserves sector origin "+region);
  }
  var zeroY=new Position((Region)19025,0,0,0);
  Check(zeroY.Y==-3456,"Regression: known-region zero Y offset is not world Y zero");
  var cache=(System.Collections.IDictionary)typeof(NavMeshManager).GetField("_regionCache",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  var missing=(RID)(ushort)65535;
  if(cache.Contains(missing))throw new Exception("Synthetic missing region already cached");
  cache[missing]=null;
  try { Check(!NavMeshManager.TryGetNavMesh(missing,out var absent)&&absent==null,"Cached missing mesh is never returned as success");
        Check(!NavMeshManager.TryGetNavMesh(missing,out absent),"Repeated missing mesh lookup remains a safe failure"); }
  finally { cache.Remove(missing); }
  var enabled=NavMeshManager.RegionManager.IsEnabled((RID)target.Region.Id);
  var file=@"navmesh\nv_4A51.nvm";
  Console.WriteLine($"TARGET region={target.Region.Id};x={target.X};y={target.Y};localX={target.XOffset};localY={target.YOffset};MapInfoEnabled={enabled};DataPk2File={FunSro.Core.Game.DataPk2.TryGetFile(file,out _)}");
  var method=type.GetMethod("TryResolveEndpoint",BindingFlags.NonPublic|BindingFlags.Static);
  foreach(var entry in new[]{("Training",target),("Start",target),("Training",new Position(6473.1f,750.7f)),("Start",new Position(float.NaN,0))})
  {
   object[] call={entry.Item2,entry.Item1,null,null}; var ok=(bool)method.Invoke(null,call);
   Console.WriteLine($"ENDPOINT role={entry.Item1};ok={ok};reason={call[3]}");
   if(float.IsNaN(entry.Item2.X)) Check(!ok && ((string)call[3]).Contains("Coordinate conversion invalid"),"Invalid coordinate blocks route");
   else if(entry.Item2.Region.Id==19025) Check(ok || ((string)call[3]).Contains("navigation data") || ((string)call[3]).StartsWith(entry.Item1+" position"),"Endpoint-specific diagnostic");
   else Check(ok,"Known Grassland endpoint still resolves");
  }
  foreach(var source in new[]{new Position((Region)19025, -11,0,0),new Position(-10369.1f,-3456f)})
  {
   object[] routeCall={source,target,null,null};var routed=(bool)type.GetMethod("TryBuild").Invoke(null,routeCall);
   Console.WriteLine($"BOUNDARY_ROUTE source=({source.X},{source.Y});region={source.Region.Id};ok={routed};reason={routeCall[3]}");
   Check(routed,"Client NavMesh validates boundary-to-Phantom training segment");
  }
  Console.WriteLine($"NAVIGATION_DIAGNOSIS {checks}/{checks}; Offline only; current TheOnly start not read"); return 0;
 }
}
