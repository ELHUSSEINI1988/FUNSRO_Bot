using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Collections.Generic;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class OasisNavigationProbe
{
 public static int Run(string[] args)
 {
  ShopReferenceProbe.Run(args);Directory.CreateDirectory(args[3]);
  var assembly=Assembly.LoadFrom(Path.Combine(args[2],"Data/Bots/FunSro.Training.dll"));
  var type=assembly.GetType("FunSro.Training.Bundle.Loop.NavLinkGraph",true);
  int checks=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
  string Semantic(Position p)=>(string)type.GetMethod("SemanticName",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{p});
  Check(Semantic(new Position(6433.8f,1090.7f))==Semantic(new Position(6433.81f,1090.71f)),"Oasis semantic aliases merge same metre and region");
  Check(Semantic(new Position(-.1f,-.1f)).StartsWith("-1_-1_"),"Oasis negative coordinates use floor, not truncation");
  var from=new Position(6433.8f,1090.7f);var goal=new Position(6450,1030);
  string fixture=Path.Combine(args[3],"synthetic-alias.json");
  void Write(bool edge)=>File.WriteAllText(fixture,JsonSerializer.Serialize(new{version="synthetic",license="AGPLv3",nodes=new Dictionary<string,object>{{"a",new{x=from.X,y=from.Y,region=from.Region.Id}},{"a-duplicate",new{x=6433.81f,y=1090.71f,region=from.Region.Id}},{"b",new{x=goal.X,y=goal.Y,region=goal.Region.Id}}},edges=edge?new Dictionary<string,object>{{"road",new{from="a-duplicate",to="b",type="walk"}}}:new Dictionary<string,object>()}));
  bool Plan(Position start,Position end)
  {var graph=type.GetMethod("Load",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{fixture});object[] call={start,end,null,null};bool ok=(bool)type.GetMethod("TryWalk",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(graph,call);Console.WriteLine("OASIS_FIXTURE result="+ok+"; reason="+call[3]);return ok;}
  Write(false);Check(!Plan(from,goal),"Disconnected graph cannot pass via overlapping start/goal anchor sets");
  Write(true);Check(Plan(from,goal),"Actual native-validated route follows Oasis alias-linked walk edge");
  Check(Plan(goal,from),"Oasis walk edge is bidirectional");
  Check(!Plan(new Position(-8532.5f,-735.7f),goal),"Missing Baghdad coverage cannot manufacture a connector");
  fixture=Path.Combine(args[2],"Data/navigation_linkage.json");
  Check(Plan(new Position(5027.25f,1686.75f),new Position(4998,1686.9999f)),"Pinned NavLink data yields an actual native-validated covered walk");
  Console.WriteLine($"OASIS_NAVIGATION {checks}/{checks}; synthetic graph with owned native geometry, no live sends");return 0;
 }
}
