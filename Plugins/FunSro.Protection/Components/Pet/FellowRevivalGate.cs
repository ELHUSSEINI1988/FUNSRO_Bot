using System;
using System.Collections.Generic;
using FunSro.Core.Components;
using FunSro.Core.Objects;
namespace FunSro.Protection.Components.Pet;

// Acknowledging the revival consumable is distinct from updating the destination pet.
internal sealed class FellowRevivalGate
{
 private object _owner;
 private readonly Dictionary<byte,(InventoryItem Item,uint Id,long Revision,ItemUseEvidence.Attempt Attempt)> _revivals=new();
 private void Select(object owner){if(!ReferenceEquals(owner,_owner)){_owner=owner;_revivals.Clear();}}
 public void Track(object owner,InventoryItem item,long revision,ItemUseEvidence.Attempt attempt)
 {Select(owner);_revivals[item.Slot]=(item,item.ItemId,revision,attempt);}
 public bool AllowSummon(object owner,InventoryItem item,InventoryItem.ServerState state,out string reason)
 {
  Select(owner);reason=null;
  if(state.Session!=null&&!ReferenceEquals(state.Session,owner))
  {reason="Pet state belongs to a different connection";return false;}
  if(state.State is not (InventoryItemState.Active or InventoryItemState.Inactive))
  {reason="Pet state is not summonable: "+state.State;return false;}
  if(!_revivals.TryGetValue(item.Slot,out var revival))return true;
  if(!ReferenceEquals(item,revival.Item)||item.ItemId!=revival.Id)
  {reason="Pet inventory identity changed after revival";return false;}
  if(revival.Attempt?.Outcome is not (ItemUseOutcome.Acknowledged or ItemUseOutcome.CompletedByState))
  {reason="Revival has no correlated acceptance: "+revival.Attempt?.Outcome;return false;}
  if(state.Revision<=revival.Revision||!ReferenceEquals(state.Session,owner))
  {reason="Waiting for confirmed destination pet state update after revival";return false;}
  return true;
 }
}
