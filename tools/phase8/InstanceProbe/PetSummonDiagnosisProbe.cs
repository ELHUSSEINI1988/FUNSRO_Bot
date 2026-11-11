using System;
using System.IO;
using System.Reflection;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class PetSummonDiagnosisProbe
{
 public static int Run(string[] args)
 {
  Kernel.OfflineMode=true;Kernel.UserPath=Path.GetFullPath(Path.Combine(args[0],"SyntheticUser"));Directory.CreateDirectory(Kernel.UserPath);Game.ClientType=GameClientType.Rigid;Game.ReferenceManager=new ReferenceManager();
  var assembly=Assembly.LoadFrom(Path.Combine(args[0],"FunSro.Protection.dll"));
  var gateType=assembly.GetType("FunSro.Protection.Components.Pet.FellowRevivalGate",true);
  var coordinator=assembly.GetType("FunSro.Protection.Components.Pet.AutoSummonAttackPet",true);
  var stateApply=typeof(InventoryItem).GetMethod("ApplyServerState",BindingFlags.NonPublic|BindingFlags.Instance);
  int n=0;void Check(bool ok,string name){if(!ok)throw new Exception(name);n++;Console.WriteLine("PASS "+name);}
  InventoryItem Pet(byte slot=55)=>new InventoryItem{Slot=slot,ItemId=41181,Amount=1,State=InventoryItemState.Dead};
  Packet Request(object owner,byte slot=20){var p=new Packet(0x704C);p.WriteByte(slot);p.Lock();ItemUseEvidence.Request(owner,p);return p;}
  Packet Response(object owner,byte status,byte slot=20,bool detail=false){var p=new Packet(0xB04C);p.WriteByte(status);if(status==1){p.WriteByte(slot);p.WriteUShort(slot==55?(ushort)1:(ushort)424);}else if(detail){p.WriteByte(0x34);p.WriteByte(0x12);p.WriteByte(0xFE);}p.Lock();ItemUseEvidence.Response(owner,p);return p;}
  object Gate()=>Activator.CreateInstance(gateType);
  void Track(object gate,object owner,InventoryItem pet,ItemUseEvidence.Attempt attempt)=>gateType.GetMethod("Track").Invoke(gate,new object[]{owner,pet,pet.CaptureServerState().Revision,attempt});
  bool Allow(object gate,object owner,InventoryItem pet){object[] call={owner,pet,pet.CaptureServerState(),null};return (bool)gateType.GetMethod("AllowSummon").Invoke(gate,call);}
  void State(object owner,InventoryItem pet,InventoryItemState state)=>stateApply.Invoke(pet,new object[]{state,owner});
  var owner=new object();var pet=Pet();var gate=Gate();var request=Request(owner);var attempt=ItemUseEvidence.For(request);Track(gate,owner,pet,attempt);
  Check(!Allow(gate,owner,pet),"Dead pet cannot be summoned");
  Response(owner,1);Check(!Allow(gate,owner,pet),"Revive ACK alone cannot authorize summon");
  pet.State=InventoryItemState.Active;Check(!Allow(gate,owner,pet),"Unversioned/local alive assignment cannot stand in for delayed server update");
  State(owner,pet,InventoryItemState.Active);Check(Allow(gate,owner,pet),"Matching confirmed state update plus revive ACK permits summon");
  var replaced=Pet();replaced.State=InventoryItemState.Active;State(owner,replaced,InventoryItemState.Active);
  Check(!Allow(gate,owner,replaced),"Replacement item object in same slot cannot inherit revival evidence");
  var savedId=pet.ItemId;pet.ItemId++;
  Check(!Allow(gate,owner,pet),"Changed pet ItemID cannot inherit revival evidence");pet.ItemId=savedId;
  State(owner,pet,InventoryItemState.Summoned);Check(!Allow(gate,owner,pet),"Server summoned state blocks duplicate cast");
  owner=new object();pet=Pet();gate=Gate();request=Request(owner);attempt=ItemUseEvidence.For(request);Track(gate,owner,pet,attempt);
  State(owner,pet,InventoryItemState.Active);Check(!Allow(gate,owner,pet),"State before ACK waits, no early summon");
  Response(owner,1);Check(Allow(gate,owner,pet),"Late matching ACK joins existing state proof without new revive");
  owner=new object();pet=Pet();gate=Gate();request=Request(owner);attempt=ItemUseEvidence.For(request);Track(gate,owner,pet,attempt);Response(owner,2,detail:true);State(owner,pet,InventoryItemState.Active);
  Check(!Allow(gate,owner,pet),"Rejected revival cannot be promoted by unrelated alive assignment");
  Check(attempt.FailureDetailHex=="3412"&&attempt.Outcome==ItemUseOutcome.Rejected,"Rejection retains exactly two opaque failure detail bytes, not invented error meaning");
  Check(attempt.CompletedTick>=attempt.SubmittedTick,"Monotonic submission/completion metadata retained");
  owner=new object();request=Request(owner,55);attempt=ItemUseEvidence.For(request);Response(owner,2,55,true);
  Check(attempt.Outcome==ItemUseOutcome.Rejected&&attempt.FailureDetailHex=="3412","Summon rejection uses same native B04C path");
  owner=new object();request=Request(owner);attempt=ItemUseEvidence.For(request);ItemUseEvidence.Request(owner,request);
  Check(ReferenceEquals(attempt,ItemUseEvidence.For(request)),"Duplicate request observation does not create a second attempt");Response(owner,1,21);Check(attempt.Outcome==ItemUseOutcome.Unknown,"Wrong consumable slot ACK cannot complete revival");
  Response(owner,1);Check(attempt.Outcome==ItemUseOutcome.Acknowledged,"Late correct slot ACK completes original attempt only");
  owner=new object();request=Request(owner,55);attempt=ItemUseEvidence.For(request);Response(owner,1,55);
  Check(attempt.Outcome==ItemUseOutcome.Acknowledged,"Summon ACK is correlated to pet slot, distinct from spawn confirmation");
  var materials=coordinator.GetMethod("MaterialsAvailable",BindingFlags.NonPublic|BindingFlags.Static);
  bool Supplies(string action,bool fellow,bool revival,bool hp)=>(bool)materials.Invoke(null,new object[]{action,fellow,revival,hp});
  Check(!Supplies("summon",true,false,false),"Missing Fellow HP potion blocks without buying");
  Check(!Supplies("revive",true,false,true),"Missing revival item blocks without consuming");
  Check(Supplies("summon",false,false,false),"Growth summon does not acquire Fellow-only HP requirement");
  var before=pet.CaptureServerState();State(owner,pet,InventoryItemState.Active);Check(before!=pet.CaptureServerState(),"Concurrent state update invalidates captured submission decision");
  Check(!Allow(gate,new object(),pet),"Different connection rejects old confirmed state");
  var builder=coordinator.GetMethod("BuildUsePacket",BindingFlags.NonPublic|BindingFlags.Static);
  Packet Build(byte source,int tid,bool modern,byte? destination)=>(Packet)builder.Invoke(null,new object[]{source,tid,modern,destination});
  Check(Build(55,0x12345678,true,null).GetBytes().SequenceEqual(new byte[]{55,0x78,0x56,0x34,0x12}),"Rigid summon wire format: slot plus native32bit Tid, no fabricated UID");
  Check(Build(20,0x12345678,true,55).GetBytes().SequenceEqual(new byte[]{20,0x78,0x56,0x34,0x12,55}),"Revive wire format adds exact destination pet slot");
  Check(Build(55,0x1234,false,null).GetBytes().SequenceEqual(new byte[]{55,0x34,0x12}),"Legacy16bit Tid unchanged");
  // Exercise actual3040 parser, without subscriptions/UI/connection. State flag only.
  var inventoryPacket=new Packet(0);inventoryPacket.WriteByte(96);inventoryPacket.WriteByte(0);inventoryPacket.Lock();
  var player=new Player(1){Inventory=new CharacterInventory(inventoryPacket)};typeof(Game).GetProperty("Player").SetValue(null,player);
  pet=Pet();player.Inventory.Add(pet);Game.ReferenceManager.ItemData[pet.ItemId]=new RefObjItem{ID=pet.ItemId,TypeID1=3,TypeID2=2,TypeID3=1,TypeID4=3};
  var handler=(IPacketHandler)Activator.CreateInstance(typeof(PacketManager).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Inventory.InventoryUpdateItemResponse",true));
  var update=new Packet(0x3040);update.WriteByte(55);update.WriteByte(64);update.WriteByte((byte)InventoryItemState.Active);update.Lock();handler.Invoke(update);
  Check(pet.State==InventoryItemState.Active&&pet.CaptureServerState().Revision==1,"Actual3040 handler records confirmed state revision");
  var other=new Packet(0x3040);other.WriteByte(54);other.WriteByte(64);other.WriteByte(1);other.Lock();handler.Invoke(other);
  Check(pet.CaptureServerState().Revision==1,"Wrong pet slot cannot change destination revision");
  var policy=assembly.GetType("FunSro.Protection.Components.Pet.AttackPetRecoveryPolicy",true);var reservation=Activator.CreateInstance(policy);var reserve=policy.GetMethod("Reserve");
  Check((bool)reserve.Invoke(reservation,new object[]{owner,(byte)55,(uint)41181,3,"summon"})&&!(bool)reserve.Invoke(reservation,new object[]{owner,(byte)55,(uint)41181,3,"summon"}),"Rejected/unknown unchanged summon remains single attempt");
  owner=new object();var traced=Build(55,pet.Record.Tid,true,null);var wire=traced.GetBytes();ItemUseEvidence.TracePetUse(traced,pet);traced.Lock();ItemUseEvidence.Request(owner,traced);
  Check(traced.GetBytes().SequenceEqual(wire),"Manual pet trace does not modify native request bytes");
  Response(owner,2,55,true);Check(ItemUseEvidence.For(traced).FailureDetailHex=="3412","Manual native pet use retains rejection details without Training");
  var actorGate=coordinator.GetMethod("CanSubmitWhile",BindingFlags.NonPublic|BindingFlags.Static);
  bool Idle(bool acting,bool pending)=>(bool)actorGate.Invoke(null,new object[]{acting,pending});
  Check(!Idle(true,false),"Native skill action defers pet submission without a timer");
  Check(!Idle(false,true),"Unresolved item use prevents conflicting pet request");
  Check(Idle(false,false),"Native action completion permits fresh preflight");
  var cancel=coordinator.GetMethod("Cancel",BindingFlags.NonPublic|BindingFlags.Static);var cts=coordinator.GetField("_cancellation",BindingFlags.NonPublic|BindingFlags.Static);var token=((System.Threading.CancellationTokenSource)cts.GetValue(null)).Token;cancel.Invoke(null,null);
  Check(token.IsCancellationRequested,"Stop cancels pending wait before another submission");
  token=((System.Threading.CancellationTokenSource)cts.GetValue(null)).Token;cancel.Invoke(null,null);Check(token.IsCancellationRequested,"Disconnect generation cancels pending wait independently");
  using(var stopSource=new System.Threading.CancellationTokenSource())
  {
   var awaiting=new AwaitCallback(null,0xB04C);var wait=awaiting.AwaitResponseAsync(10000,stopSource.Token);stopSource.Cancel();wait.GetAwaiter().GetResult();
   Check(awaiting.IsClosed&&!awaiting.IsCompleted&&!awaiting.HasTimedOut,"Actual native ACK wait exits on Stop, not success or timeout");
  }
  owner=new object();var overlapA=Request(owner,20);var overlapB=Request(owner,20);
  Response(owner,1,20);Check(ItemUseEvidence.HasPending(owner),"One of two overlapping slot ACKs cannot release outstanding use");
  Response(owner,1,20);Check(!ItemUseEvidence.HasPending(owner),"All overlapping slot responses release global in-flight fence");
  Check(ItemUseEvidence.For(overlapA).Outcome==ItemUseOutcome.Unknown&&ItemUseEvidence.For(overlapB).Outcome==ItemUseOutcome.Unknown,"Ambiguous slot responses never fabricate attempt success");
  owner=new object();var pendingRevive=Request(owner,20);var potion=Request(owner,21);
  Response(owner,2);Check(ItemUseEvidence.HasPending(owner),"Slotless failure with another outstanding use remains fenced");
  Response(owner,1,21);Check(!ItemUseEvidence.HasPending(owner),"Slotless rejection plus matching ACK account for all responses");
  Check(ItemUseEvidence.For(pendingRevive).Outcome==ItemUseOutcome.Unknown,"Drained ambiguous revive remains Unknown and cannot authorize summon");
  owner=new object();Request(owner,20);Request(owner,21);Response(owner,2);Response(owner,1,22);
  Check(ItemUseEvidence.HasPending(owner),"Unrelated slot ACK cannot discharge unresolved requests");
  owner=new object();Request(owner,20);Request(owner,20);Response(owner,1,20);
  Check(ItemUseEvidence.HasPending(owner),"Missing final ACK stays fenced without timeout clearing");
  Console.WriteLine($"PET_SUMMON_DIAGNOSIS {n}/{n}; synthetic responses, actual parser and packet builder; no live use");return 0;
 }
}

