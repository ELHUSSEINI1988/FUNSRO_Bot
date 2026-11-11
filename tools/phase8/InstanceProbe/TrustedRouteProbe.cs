using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class TrustedRouteProbe
{
 public static int Run(string[] args)
 {
  ShopReferenceProbe.Run(args);
  var assembly=Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[2]),"Data","Bots","FunSro.Training.dll"));
  var type=assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder",true);
  // Source: native Current capture, 2026-10-30. Destination: actual three-kill camp, FINAL_ACCEPTANCE_20261028.md.
  var source=new Position((Region)(ushort)24488,388.583f,606.9618f,-82.52062f);
  var target=new Position(6473.1f,750.7f);
  if(args.Length>=8)
  {
   source=new Position(float.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[5],System.Globalization.CultureInfo.InvariantCulture));
   target=new Position(float.Parse(args[6],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[7],System.Globalization.CultureInfo.InvariantCulture));
  }
  object[] call={source,target,null,null};
  if(!(bool)type.GetMethod("TryBuild").Invoke(null,call))throw new Exception("No verified NavMesh route: "+call[3]);
  var route=(List<Position>)call[2];if(route.Count==0)throw new Exception("Empty route");
  var prior=source;
  foreach(var point in route){if(point.DistanceTo(prior)>85.1||!float.IsFinite(point.ZOffset))throw new Exception("Unsafe route step");prior=point;}
  if(prior.DistanceTo(target)>1)throw new Exception("Route does not reach recorded destination");
  var commands=route.Select(p=>(string)type.GetMethod("ToMoveCommand").Invoke(null,new object[]{p})).ToArray();
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3])));File.WriteAllLines(args[3],commands);
  foreach(var command in commands)Console.WriteLine(command);
  var store=assembly.GetType("FunSro.Training.Bundle.Loop.AutomaticRouteStore",false);
  if(store!=null)
  {
   object[] prepared={source,target,null,null,null};
   if(!(bool)store.GetMethod("TryPrepare").Invoke(null,prepared))throw new Exception("Route storage failed: "+prepared[4]);
   var path=(string)prepared[3];if(!File.Exists(path))throw new Exception("Route not saved");
   Console.WriteLine("PASS generated route saved privately");
   File.WriteAllText(path,"move NaN 0 0 0 0");
   object[] refreshed={source,target,null,null,null};
   if(!(bool)store.GetMethod("TryPrepare").Invoke(null,refreshed)||File.ReadAllText(path).Contains("NaN"))throw new Exception("Bad cache reused");
   Console.WriteLine("PASS corrupt route cache regenerated and revalidated");
  }
  Console.WriteLine("TRUSTED_ROUTE_PASS waypoints="+route.Count+"; owned NavMesh read-only; route generated only, NO movement or target presence proved");return 0;
 }
}
