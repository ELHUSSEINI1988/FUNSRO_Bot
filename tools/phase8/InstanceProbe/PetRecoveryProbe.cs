using System;
using System.IO;
using System.Reflection;
using FunSro.Core;
namespace InstanceProbe;
internal static class PetRecoveryProbe
{
 public static int Run(string[] args)
 {
  Kernel.OfflineMode=true;
  var assembly=Assembly.LoadFrom(Path.Combine(args[0],"FunSro.Protection.dll"));
  var type=assembly.GetType("FunSro.Protection.Components.Pet.AttackPetRecoveryPolicy",true);
  var policy=Activator.CreateInstance(type);var owner=new object();int n=0;
  bool Reserve(object o,byte slot,uint item,int state,string action)=>(bool)type.GetMethod("Reserve").Invoke(policy,new object[]{o,slot,item,state,action});
  void Observe(int state)=>type.GetMethod("Observe").Invoke(policy,new object[]{owner,(byte)17,(uint)100,state});
  void Check(bool ok,string name){if(!ok)throw new Exception(name);n++;Console.WriteLine("PASS "+name);}
  Check(Reserve(owner,17,100,4,"revive"),"Dead pet permits first revive");
  Check(!Reserve(owner,17,100,4,"revive"),"Unchanged dead state never duplicates revive");
  Observe(1);Check(Reserve(owner,17,100,1,"summon"),"Server revival permits subsequent summon without kill event");
  Check(!Reserve(owner,17,100,1,"summon"),"Unconfirmed summon cannot duplicate");
  Observe(2);Observe(4);Check(Reserve(owner,17,100,4,"revive"),"New observed death permits recovery");
  Check(Reserve(owner,18,200,4,"revive"),"Other pet slot independent");
  Check(Reserve(new object(),17,100,4,"revive"),"New connection discards prior ownership");
  var coordinator=assembly.GetType("FunSro.Protection.Components.Pet.AutoSummonAttackPet",true);
  coordinator.GetMethod("Evaluate",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
  Check((int)coordinator.GetField("_busy",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)==0,"Offline evaluation cannot queue item use or retain busy");
  var gate=coordinator.GetMethod("CanRecover",BindingFlags.NonPublic|BindingFlags.Static);
  bool Can(bool current,FunSro.Core.Objects.LifeState life,bool sorting)=>(bool)gate.Invoke(null,new object[]{current,life,sorting});
  var alive=FunSro.Core.Objects.LifeState.Alive;
  Check(Can(true,alive,false),"Current living player can recover; combat is not an extra gate absent from native kill-event path");
  Check(!Can(false,alive,false),"Stop or replacement session blocks recovery");
  Check(!Can(true,FunSro.Core.Objects.LifeState.Dead,false),"Dead owner blocks recovery");
  Check(!Can(true,alive,true),"Inventory sorting blocks recovery");
  var cancellationField=coordinator.GetField("_cancellation",BindingFlags.NonPublic|BindingFlags.Static);
  var previous=(System.Threading.CancellationTokenSource)cancellationField.GetValue(null);var token=previous.Token;
  coordinator.GetMethod("Cancel",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
  Check(token.IsCancellationRequested,"Stop cancels outstanding action token");
  Check(!((System.Threading.CancellationTokenSource)cancellationField.GetValue(null)).IsCancellationRequested,"New generation owns independent cancellation token");
  Check(Reserve(owner,18,200,4,"revive"),"Connection replacement resets ownership, not timeout retry");
  Console.WriteLine($"PET_RECOVERY {n}/{n}; policy and Offline coordinator tests, not live spawn proof");return 0;
 }
}

