using System;
using System.Collections.Generic;
using FunSro.Core.Objects;
namespace FunSro.Protection.Components.Pet;
internal sealed class AttackPetRecoveryPolicy
{
 private readonly object _sync=new();
 private object _owner;
 internal Func<long> Clock=()=>Environment.TickCount64;
 private long? _lastFellowSummonTick;
 private readonly Dictionary<byte,(uint item,int state,string action)> _attempts=new();
 private readonly Dictionary<byte,long> _attemptRevisions=new();
 private readonly Dictionary<byte,(InventoryItem Item,long Revision)> _observations=new();
 private void Select(object owner){if(!ReferenceEquals(owner,_owner)){_owner=owner;_attempts.Clear();_observations.Clear();_attemptRevisions.Clear();_lastFellowSummonTick=null;}}
 public long SummonWait(object owner,byte slot,uint item)
 {
  lock(_sync){Select(owner);
   if(!_observations.TryGetValue(slot,out var known)||known.Item.ItemId!=item||!known.Item.Record.IsFellowPet)return 0;
   if(!_lastFellowSummonTick.HasValue)return 0;
   return Math.Clamp(30000-(Clock()-_lastFellowSummonTick.Value),0,30000);}
 }
 public bool Reserve(object owner,byte slot,uint item,int state,string action)
 {
  lock(_sync){Select(owner);var key=(item,state,action);
   if(_attempts.TryGetValue(slot,out var previous)&&previous==key)return false;
   if(action=="summon"&&SummonWait(owner,slot,item)>0)return false;
   if(action=="summon"&&_observations.TryGetValue(slot,out var known)&&known.Item.ItemId==item&&known.Item.Record.IsFellowPet)_lastFellowSummonTick=Clock();
   _attempts[slot]=key;_attemptRevisions[slot]=_observations.TryGetValue(slot,out var observed)?observed.Revision:-1;return true;}
 }
 public void Observe(object owner,byte slot,uint item,int state)
 {lock(_sync){Select(owner);if(_attempts.TryGetValue(slot,out var p)&&(p.item!=item||p.state!=state))_attempts.Remove(slot);}}
 public void ObserveServerState(object owner,InventoryItem item,InventoryItem.ServerState state)
 {
  lock(_sync)
  {
   Select(owner);
   if(state.Session!=null&&!ReferenceEquals(state.Session,owner))return;
   if(_observations.TryGetValue(item.Slot,out var seen)&&ReferenceEquals(seen.Item,item)&&state.Revision<=seen.Revision)
   {
    // A queued spawn proof may arrive after the newer despawn observation. It can
    // release only a reservation made BEFORE that spawn, never a newer request.
    if(state.State==FunSro.Core.Objects.InventoryItemState.Summoned&&_attempts.TryGetValue(item.Slot,out var prior)
       &&prior.item==item.ItemId&&prior.action=="summon"&&_attemptRevisions[item.Slot]<state.Revision)_attempts.Remove(item.Slot);
    return;
   }
   if(state.State==FunSro.Core.Objects.InventoryItemState.Summoned&&item.Record.IsFellowPet)_lastFellowSummonTick=Clock();
   _observations[item.Slot]=(item,state.Revision);
   Observe(owner,item.Slot,item.ItemId,(int)state.State);
  }
 }
}
