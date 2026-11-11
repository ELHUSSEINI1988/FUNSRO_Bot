using System;
using System.Linq;
using System.Collections.Generic;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class ShoppingProbe
{
    public static int Run()
    {
        Kernel.OfflineMode = true; int checks=0, count=0, calls=0; bool stopped=false, full=false;
        void Check(bool ok,string name) { if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name); }
        string Supply(int desired,int max,Func<int,bool> buy,int limit=256)=>ShoppingSupply.Run(desired,max,()=>count,n=>{calls++;return buy(n);},()=>stopped,()=>full,limit);
        Check(Supply(12,5,n=>{count+=n;return true;})=="Completed"&&calls==3&&count==12,"Sequential confirmed stock replenishment");
        calls=0;Check(Supply(12,5,n=>true)=="Completed"&&calls==0,"Already supplied sends nothing");
        count=0;Check(Supply(12,5,n=>false)=="PurchaseNotConfirmed"&&calls==1,"Rejected purchase stops once");
        calls=0;Check(Supply(12,5,n=>true)=="PurchaseNotConfirmed"&&calls==1,"ACK without inventory gain fails without decrement or retry");
        count=0;calls=0;Check(Supply(5,5,n=>{System.Threading.Thread.Sleep(50);count+=n;return true;})=="Completed"&&calls==1,"Delayed confirmed operation completes before next request");
        count=0;calls=0;Check(Supply(5,5,n=>{count++;return true;})=="UnexpectedInventoryChange"&&calls==1,"Partial/unrelated inventory change stops");
        stopped=true;calls=0;Check(Supply(5,5,n=>true)=="Interrupted"&&calls==0,"Stop before purchase");stopped=false;
        count=0;calls=0;Check(Supply(10,5,n=>{count+=n;stopped=true;return true;})=="Interrupted"&&calls==1,"Stop after first confirmed purchase prevents next");stopped=false;
        count=0;calls=0;full=true;Check(Supply(5,5,n=>true)=="InventoryFull"&&calls==0,"Full inventory blocks purchase");full=false;
        Check(Supply(-1,5,n=>true)=="InvalidPlan","Negative desired amount rejected");Check(Supply(5,65536,n=>true)=="InvalidPlan","Oversized packet count rejected");
        count=0;calls=0;Check(Supply(int.MaxValue,65535,n=>{count+=n;return true;},2)=="ProgressLimit"&&calls==2,"Overflow safe operation budget");
        var slots=new List<InventoryStackSort.Slot>{new(13,1,2,10),new(14,1,3,10)};calls=0;
        Check(InventoryStackSort.Run(()=>slots.ToArray(),(s,t,n)=>{calls++;return false;},()=>false,64)=="MoveRejectedOrTimedOut"&&calls==1,"Shop merge rejection cannot loop forever");
        calls=0;Check(InventoryStackSort.Run(()=>slots.ToArray(),(s,t,n)=>{calls++;return true;},()=>false,64)=="ConfirmedStateMismatch"&&calls==1,"Shop merge ACK without update cannot loop forever");
        Check(InventoryStackSort.Run(()=>slots.ToArray(),(s,t,n)=>{slots.Clear();slots.Add(new(t,1,5,10));return true;},()=>false,64)=="Completed"&&slots.Sum(x=>x.Amount)==5,"Shop merge preserves quantities");
        ShoppingManager.Enabled=true; ShoppingManager.Run("SYNTHETIC_NPC");
        Check(ShoppingManager.Finished&&!ShoppingManager.Running&&!ShoppingManager.LastRunSucceeded,"Failed NPC selection releases busy state and never reports success Offline");
        Console.WriteLine("SHOPPING_PASS checks="+checks+"; mocks only, no NPC packet or gold spent");return 0;
    }
}
