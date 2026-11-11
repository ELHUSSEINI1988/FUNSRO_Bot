using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class InventorySortProbe
{
 public static int Run()
 {
  int checks=0;
  void Check(bool ok,string name) { if(!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
  var items=new List<InventoryStackSort.Slot>(); int calls=0; bool fail=false, cancel=false, mutate=false, noUpdate=false;
  string Run()=>InventoryStackSort.Run(()=>items.ToArray(),(s,d,n)=>{
   calls++; Thread.Sleep(2); if(fail)return false; if(noUpdate)return true;
   var a=items.Single(i=>i.Index==s);var b=items.Single(i=>i.Index==d);items.Remove(a);items.Remove(b);
   if(a.Amount>n)items.Add(a with {Amount=a.Amount-n});items.Add(b with {Amount=b.Amount+n});
   if(mutate)items.Add(new(63,99,1,1));return true;
  },()=>cancel,64);
  for(byte i=13;i<45;i++) items.Add(new(i,1,1,100));
  Check(Run()=="Completed" && calls==31 && items.Sum(i=>i.Amount)==32,"More than ten confirmed sequential merges complete without repetition");
  items.Clear();calls=0;Check(Run()=="Completed" && calls==0,"Empty inventory");
  items.Add(new(18,2,1,1));items.Add(new(25,3,10,10));Check(Run()=="Completed","Unsorted distinct items and empty slots preserve stack-only semantics");
  items.Clear();items.Add(new(13,1,4,10));items.Add(new(19,1,8,10));Check(Run()=="Completed" && items.Sum(i=>i.Amount)==12,"Identical items partial fill keeps quantities");
  items.Clear();calls=0;items.Add(new(32,38534,496,500));items.Add(new(45,38534,500,500));items.Add(new(47,38534,500,500));
  items.Add(new(23,24196,2,3));items.Add(new(46,24196,3,3));items.Add(new(48,24196,3,3));items.Add(new(73,5947,1,10));items.Add(new(77,5947,10,10));
  Check(Run()=="Completed" && calls==0 && items.Count==8,"TheOnly confirmed fixture has no eligible partial pair and sends no Move");
  items.Clear();calls=0;items.Add(new(13,11,1,10));items.Add(new(14,12,1,10));
  Check(Run()=="Completed" && calls==0,"Different ItemIDs with identical counts never merge");
  void Pair(){items.Clear();items.Add(new(13,1,1,10));items.Add(new(14,1,1,10));}
  Pair();fail=true;Check(Run()=="MoveRejectedOrTimedOut","Server rejection or timeout stops without retry");fail=false;
  Pair();noUpdate=true;Check(Run()=="ConfirmedStateMismatch","Acknowledgement without state update cannot claim success");noUpdate=false;
  Pair();mutate=true;Check(Run()=="ConfirmedStateMismatch","Concurrent inventory change stops safely");mutate=false;
  Pair();cancel=true;calls=0;Check(Run()=="Interrupted" && calls==0,"Cancellation sends no next move");cancel=false;
  Pair();Check(Run()=="Completed","Next invocation works after cancellation/failure");
  var invoke=typeof(FunSro.Core.Network.AwaitCallback).GetMethod("Invoke",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
  var ack=new FunSro.Core.Network.AwaitCallback(_=>FunSro.Core.Network.AwaitCallbackResult.Success,0xB034);
  var delayed=System.Threading.Tasks.Task.Run(()=>{Thread.Sleep(650);invoke.Invoke(ack,new object[]{new FunSro.Core.Network.Packet(0xB034)});});
  ack.AwaitResponse(1500); delayed.Wait();Check(ack.IsCompleted,"Real callback accepts delayed 650ms acknowledgement beyond former 500ms");
  var timeout=new FunSro.Core.Network.AwaitCallback(_=>FunSro.Core.Network.AwaitCallbackResult.Success,0xB034);
  timeout.AwaitResponse(5);Check(!timeout.IsCompleted && timeout.IsClosed && timeout.HasTimedOut,"Actual callback timeout closes without success and reports timeout");
  var rejected=new FunSro.Core.Network.AwaitCallback(_=>FunSro.Core.Network.AwaitCallbackResult.Fail,0xB034);
  invoke.Invoke(rejected,new object[]{new FunSro.Core.Network.Packet(0xB034)});Check(!rejected.IsCompleted && !rejected.HasTimedOut,"Actual server rejection not counted as completion or timeout");
  var inventory=(CharacterInventory)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CharacterInventory));
  inventory.Sort();Check(!inventory.IsSorting,"Busy flag released on unavailable-session exit");
  inventory.Sort();Check(!inventory.IsSorting,"Repeated rejected Sort leaves no stuck busy flag");
  var logs=new List<string>();FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog",new Action<string,FunSro.Core.LogLevel>((message,_)=>logs.Add(message)));
  var busy=typeof(CharacterInventory).GetField("_sortRunning",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
  busy.SetValue(inventory,1);inventory.Sort();Check(inventory.IsSorting && logs.Any(l=>l.Contains("InProgress")),"Duplicate Sort logs InProgress and cannot release another owner's lease");busy.SetValue(inventory,0);
  var player=(Player)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Player));
  typeof(InventoryItemCollection).GetField("_collection",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(inventory,new List<InventoryItem>());
  inventory.Capacity=64;player.Inventory=inventory;
  typeof(FunSro.Core.Game).GetProperty("Player").SetValue(null,player);typeof(FunSro.Core.Game).GetProperty("Ready").SetValue(null,true);FunSro.Core.Kernel.Bot=new FunSro.Core.Bot();
  inventory.Sort();Check(logs.Any(l=>l.Contains("NoEligibleStacks")) && !inventory.IsSorting,"Actual empty-inventory Sort logs NoEligibleStacks and releases lease without network");
  typeof(FunSro.Core.Game).GetProperty("Ready").SetValue(null,false);typeof(FunSro.Core.Game).GetProperty("Player").SetValue(null,null);
  Check(typeof(CharacterInventory).GetMethod("MoveItem",new[]{typeof(byte),typeof(byte),typeof(ushort)})!=null,"Original MoveItem ABI retained for plugins");
  Console.WriteLine("INVENTORY_SORT_PASS checks="+checks+"; mock transport only; live NOT TESTED");return 0;
 }
}
