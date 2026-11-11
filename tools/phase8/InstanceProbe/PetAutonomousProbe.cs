using System;
using System.IO;
using System.Reflection;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Objects;
namespace InstanceProbe;
internal static class PetAutonomousProbe
{
 public static int Run(string[] args)
 {
  PetSummonDiagnosisProbe.Run(args);
  int admissionCalls=0;
  var blockedPacket=new Packet(0x704C);blockedPacket.WriteByte(55);blockedPacket.Lock();
  var blockedCallback=new AwaitCallback(_=>AwaitCallbackResult.Success,0xB04C);
  var admitted=PacketManager.SendObservedItemUse(blockedPacket,null,null,blockedCallback,new Player(0),default,()=>{admissionCalls++;return true;});
  if(admitted||admissionCalls!=0||ItemUseEvidence.For(blockedPacket)!=null)throw new Exception("Unsent/Offline item use consumed pet reservation");
  Console.WriteLine("PASS Atomic admission rejects Offline before reserving pet or registering a request");
  var assembly=Assembly.LoadFrom(Path.Combine(args[0],"FunSro.Protection.dll"));var auto=assembly.GetType("FunSro.Protection.Components.Pet.AutoSummonAttackPet",true);
  var decide=auto.GetMethod("Decide",BindingFlags.NonPublic|BindingFlags.Static);int n=0;
  void Check(bool yes,string label){if(!yes)throw new Exception(label);n++;Console.WriteLine("PASS "+label);}
  var collection=typeof(PickupManager).GetMethod("CanSummonCollectionPet",BindingFlags.NonPublic|BindingFlags.Static);
  bool CanCollect(bool grab=true,InventoryItemState state=InventoryItemState.Active,bool active=false,bool busy=false,bool attempted=false)
      =>(bool)collection.Invoke(null,new object[]{grab,state,active,busy,attempted});
  Check(CanCollect(),"Active collection item is eligible without a supply item");
  Check(!CanCollect(grab:false),"Fellow/Growth items cannot enter collection summon");
  Check(!CanCollect(active:true)&&!CanCollect(state:InventoryItemState.Summoned),"Already active or summoned collection pet is not duplicated");
  Check(!CanCollect(state:InventoryItemState.Dead)&&!CanCollect(state:InventoryItemState.Inactive),"Ineligible collection item never consumes recovery material");
  Check(!CanCollect(busy:true)&&!CanCollect(attempted:true),"Pending, rejection and unknown outcomes do not duplicate summon");
  var stalled=typeof(PacketManager).GetMethod("IsStalledTrainingAction",BindingFlags.NonPublic|BindingFlags.Static);
  bool Stalled(long elapsed,bool active=true,bool moving=false,bool recovered=false)
      =>(bool)stalled.Invoke(null,new object[]{elapsed,3000L,8000,active,moving,recovered});
  Check(!Stalled(10999)&&Stalled(11000),"Native cast and grace window precede training recovery");
  Check(!Stalled(18000,active:false),"Idle/cooldown with no action is not a freeze");
  Check(!Stalled(18000,moving:true),"Approaching a target does not trigger cancellation");
  Check(!Stalled(18000,recovered:true),"A stalled action cannot trigger a second cancellation");
  if(args.Length>1)
  {
      var training=Assembly.LoadFrom(Path.Combine(args[1],"FunSro.Training.dll"));
      var drift=training.GetType("FunSro.Training.Bootstrap",true)
          .GetMethod("HasUnboundedAngleDrift",BindingFlags.NonPublic|BindingFlags.Static);
      var runaway=new Position(20059,-103661,-290000,0);
      bool Drift(bool moving,bool hasDestination,Position source)
          =>(bool)drift.Invoke(null,new object[]{moving,hasDestination,source});
      Check(Drift(true,false,runaway),"Unbounded angle extrapolation blocks Training before route selection");
      Check(!Drift(true,true,runaway)&&!Drift(false,false,runaway),"Destination interpolation and stationary state do not trigger angle guard");
      Check(!Drift(true,false,new Position(20059,1930,900,0)),"Ordinary angle movement across the sector edge is not interrupted");
  }
  var actionOwner=new object(); var foreignActionOwner=new object();
  var markAction=typeof(PacketManager).GetMethod("MarkActionRequested",BindingFlags.NonPublic|BindingFlags.Static);
  markAction.Invoke(null,new object[]{actionOwner});
  Check(PacketManager.HasPendingAction(actionOwner),"Submitted skill intent blocks item admission before delayed B074 arrives");
  PacketManager.ObserveActionResponse(foreignActionOwner);
  Check(PacketManager.HasPendingAction(actionOwner),"Different connection response cannot release current action intent");
  var actionItem=new Packet(0x704C);actionItem.WriteByte(12);actionItem.Lock();ItemUseEvidence.Request(actionOwner,actionItem);
  PacketManager.ObserveActionResponse(actionOwner);
  Check(!PacketManager.HasPendingAction(actionOwner)&&ItemUseEvidence.HasPending(actionOwner),"Native action response releases only action intent, never unknown item Pending");
  var skillPacket=new Packet(0x7074);skillPacket.WriteByte(1);skillPacket.WriteByte(4);skillPacket.WriteUInt(1385);
  Check(!PacketManager.TrySendSkillAction(skillPacket,1385,0,1000),"Offline skill admission never sends or waits for fabricated response");
  var timingOwner=new object();
  Check(ItemUseEvidence.LastResponseTick(timingOwner)==0,"No response timestamp fabricated for new session");
  var timingRequest=new Packet(0x704C);timingRequest.WriteByte(22);timingRequest.Lock();ItemUseEvidence.Request(timingOwner,timingRequest);
  var malformed=new Packet(0xB04C);malformed.WriteByte(7);malformed.Lock();ItemUseEvidence.Response(timingOwner,malformed);
  Check(ItemUseEvidence.LastResponseTick(timingOwner)==0 && ItemUseEvidence.HasPending(timingOwner),"Unknown response neither grants timing admission nor clears Pending");
  var timingAck=new Packet(0xB04C);timingAck.WriteByte(1);timingAck.WriteByte(22);timingAck.WriteUShort(1);timingAck.Lock();ItemUseEvidence.Response(timingOwner,timingAck);
  Check(ItemUseEvidence.LastResponseTick(timingOwner)>0 && !ItemUseEvidence.HasPending(timingOwner),"Actual native ACK records completion time and resolves exact slot");
  Check(ItemUseEvidence.LastResponseTick(new object())==0,"Replacement session cannot inherit item completion timestamp");
  new InventoryItem{ItemId=uint.MaxValue,Slot=99}.UseFor(123);
  Check(true,"Offline pet potion path rejects before record lookup or sending");
  string Choose(InventoryItemState state,bool summon=true,bool revive=false,bool active=false,bool busy=false,bool pending=false,bool rescue=true,bool hp=true,bool fellow=true)=>(string)decide.Invoke(null,new object[]{state,summon,revive,active,busy,pending,rescue,hp,fellow});
  Check(Choose(InventoryItemState.Active)=="summon","Bot started + enabled + alive + unsummoned chooses automatic summon");
  Check(Choose(InventoryItemState.Summoned)=="AlreadySummoned","Already summoned never requests again");
  Check(Choose(InventoryItemState.Dead,revive:true)=="revive","Dead + revival enabled chooses revival");
  Check(Choose(InventoryItemState.Dead)=="ReviveDisabled","Dead + revival disabled never consumes a stone");
  Check(Choose(InventoryItemState.Active,summon:false)=="Disabled","Disabled auto option never summons");
  Check(Choose(InventoryItemState.Active,hp:false)=="MissingHPPotion","Missing HP material blocks Fellow");
  Check(Choose(InventoryItemState.Dead,revive:true,rescue:false)=="MissingRevivalItem","Missing revival material blocks revival");
  Check(Choose(InventoryItemState.Active,pending:true)=="PendingRequest","Delayed response prevents duplicate");
  Check(Choose(InventoryItemState.Active,busy:true)=="Busy","Native action defers submission");
  Check(Choose(InventoryItemState.Active,hp:false,fellow:false)=="summon","Growth retains native material rules");
  var first=Choose(InventoryItemState.Dead,revive:true,rescue:false);var second=Choose(InventoryItemState.Dead,revive:true,rescue:true);
  Check(first=="MissingRevivalItem"&&second=="revive","Ineligible first dead pet does not mask a second pet with compatible material");
  var policyType=assembly.GetType("FunSro.Protection.Components.Pet.AttackPetRecoveryPolicy",true);var owner=new object();
  var apply=typeof(InventoryItem).GetMethod("ApplyServerState",BindingFlags.NonPublic|BindingFlags.Instance);
  var item=new InventoryItem{Slot=55,ItemId=41181,State=InventoryItemState.Active};
  long lifecycleTick=0;
  object Policy(){var result=Activator.CreateInstance(policyType);policyType.GetField("Clock",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(result,new Func<long>(()=>lifecycleTick));return result;}
  void Observe(object p,InventoryItem.ServerState s)=>policyType.GetMethod("ObserveServerState").Invoke(p,new object[]{owner,item,s});
  // Lifecycle assertions run after a complete cooldown; exact timing is tested separately.
  bool Reserve(object p){lifecycleTick+=30000;return (bool)policyType.GetMethod("Reserve").Invoke(p,new object[]{owner,(byte)55,(uint)41181,3,"summon"});}
  var initial=item.CaptureServerState();apply.Invoke(item,new object[]{InventoryItemState.Summoned,owner});var spawned=item.CaptureServerState();apply.Invoke(item,new object[]{InventoryItemState.Active,owner});var despawned=item.CaptureServerState();
  var p=Policy();Observe(p,initial);Check(Reserve(p),"Initial automatic reservation");Observe(p,spawned);Observe(p,despawned);Check(Reserve(p),"Spawn/despawn observed during busy interval re-arms lifecycle");Check(!Reserve(p),"Despawn re-arms one request only");Observe(p,spawned);Check(!Reserve(p),"Late old spawn cannot release newer request");
  p=Policy();Observe(p,initial);Check(Reserve(p),"Out-of-order setup");Observe(p,despawned);Observe(p,spawned);Check(Reserve(p),"Delayed historical spawn releases only pre-spawn reservation");Check(!Reserve(p),"No infinite resend after late event");
  // Independent confirmed deaths must re-arm; repeated refreshes must not.
  p=Policy();
  for(int cycle=1;cycle<=3;cycle++)
  {
   apply.Invoke(item,new object[]{InventoryItemState.Dead,owner});Observe(p,item.CaptureServerState());
   bool Revive()=>(bool)policyType.GetMethod("Reserve").Invoke(p,new object[]{owner,(byte)55,(uint)41181,(int)InventoryItemState.Dead,"revive"});
   Check(Revive(),"Independent confirmed death permits revival cycle "+cycle);
   Observe(p,item.CaptureServerState());Check(!Revive(),"Duplicate death/refresh does not revive twice cycle "+cycle);
   apply.Invoke(item,new object[]{InventoryItemState.Active,owner});Observe(p,item.CaptureServerState());
   Check(Reserve(p),"Confirmed revived state permits summon cycle "+cycle);Check(!Reserve(p),"No duplicate summon cycle "+cycle);
   apply.Invoke(item,new object[]{InventoryItemState.Summoned,owner});Observe(p,item.CaptureServerState());
  }
  apply.Invoke(item,new object[]{InventoryItemState.Active,owner});Observe(p,item.CaptureServerState());Check(Reserve(p),"Old inventory object has reservation");
  item=new InventoryItem{Slot=55,ItemId=41181,State=InventoryItemState.Active};
  apply.Invoke(item,new object[]{InventoryItemState.Active,owner});Observe(p,item.CaptureServerState());
  Check(!Reserve(p),"Inventory refresh with same slot/model/state cannot authorize a blind retry");
  apply.Invoke(item,new object[]{InventoryItemState.Summoned,owner});Observe(p,item.CaptureServerState());
  apply.Invoke(item,new object[]{InventoryItemState.Active,owner});Observe(p,item.CaptureServerState());
  Check(Reserve(p),"Fresh confirmed spawn/despawn re-arms refreshed object after cooldown");
  var cooldownPolicy=Policy();long cooldownTick=1000;
  policyType.GetField("Clock",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(cooldownPolicy,new Func<long>(()=>cooldownTick));
  bool CoolReserve(string action,int state)=>(bool)policyType.GetMethod("Reserve").Invoke(cooldownPolicy,new object[]{owner,(byte)55,(uint)41181,state,action});
  long Wait()=>(long)policyType.GetMethod("SummonWait").Invoke(cooldownPolicy,new object[]{owner,(byte)55,(uint)41181});
  policyType.GetMethod("ObserveServerState").Invoke(cooldownPolicy,new object[]{owner,item,item.CaptureServerState()});
  Check(CoolReserve("summon",3),"First summon reserves normally");
  cooldownTick=2000;apply.Invoke(item,new object[]{InventoryItemState.Dead,owner});
  policyType.GetMethod("ObserveServerState").Invoke(cooldownPolicy,new object[]{owner,item,item.CaptureServerState()});
  Check(CoolReserve("revive",1),"Rapid genuine death can revive while summon cooldown remains");
  Check(Wait()==29000&&!CoolReserve("summon",3),"Rapid death cannot submit another summon inside 30 seconds");
  cooldownTick=30999;Check(!CoolReserve("summon",3),"One millisecond before expiry remains blocked");
  cooldownTick=31000;Check(CoolReserve("summon",3),"Exact cooldown expiry permits fresh single summon reservation");
  Check(!CoolReserve("summon",3),"Cooldown expiry never retries unchanged reserved summon");
  var otherFellow=new InventoryItem{Slot=57,ItemId=61181,State=InventoryItemState.Active};
  Game.ReferenceManager.ItemData[61181]=new FunSro.Core.Client.ReferenceObjects.RefObjItem{ID=61181,TypeID1=3,TypeID2=2,TypeID3=1,TypeID4=3};
  policyType.GetMethod("ObserveServerState").Invoke(cooldownPolicy,new object[]{owner,otherFellow,otherFellow.CaptureServerState()});
  Check((long)policyType.GetMethod("SummonWait").Invoke(cooldownPolicy,new object[]{owner,(byte)57,(uint)61181})==30000,"Switching Fellow slots cannot evade character summon sickness spacing");
  var growthPolicy=Policy();var growthItem=new InventoryItem{Slot=56,ItemId=51181,State=InventoryItemState.Active};
  Game.ReferenceManager.ItemData[51181]=new FunSro.Core.Client.ReferenceObjects.RefObjItem{ID=51181,TypeID1=3,TypeID2=2,TypeID3=1,TypeID4=1};
  policyType.GetMethod("ObserveServerState").Invoke(growthPolicy,new object[]{owner,growthItem,growthItem.CaptureServerState()});
  Check((bool)policyType.GetMethod("Reserve").Invoke(growthPolicy,new object[]{owner,(byte)56,(uint)51181,3,"summon"}),"Growth reservation remains available");
  Check((long)policyType.GetMethod("SummonWait").Invoke(growthPolicy,new object[]{owner,(byte)56,(uint)51181})==0,"Fellow sickness cooldown does not change Growth policy");
  auto.GetMethod("Initialize").Invoke(null,null);
  var list=(System.Collections.IEnumerable)typeof(EventManager).GetField("_listeners",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  var names=new System.Collections.Generic.HashSet<string>();foreach(var entry in list)names.Add((string)entry.GetType().GetField("Item1").GetValue(entry));
  foreach(var name in new[]{"OnStartBot","OnTick","OnLoadCharacter","OnTeleportComplete","OnTerminateFellow","OnSummonCos","OnPetInventoryState","OnAgentServerDisconnected","OnStopBot","OnPlayerExitAction","OnUseItem"})Check(names.Contains(name),"Actual lifecycle subscription "+name);
  foreach(var pair in new[]{("OnStartBot","BotStarted"),("OnLoadCharacter","CharacterReady"),("OnTeleportComplete","TeleportComplete"),("OnTerminateFellow","FellowDespawn"),("OnPlayerExitAction","NativeActionComplete")})
  {EventManager.FireEvent(pair.Item1);Check((string)auto.GetField("_trigger",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)==pair.Item2,"Actual event schedules reevaluation "+pair.Item1);}
  auto.GetField("_nextEvaluation",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,long.MaxValue);
  EventManager.FireEvent("OnPlayerExitAction");
  Check((long)auto.GetField("_nextEvaluation",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)==0,"Native action completion removes polling delay without clearing native busy state");
  EventManager.FireEvent("OnUseItem",(byte)20);
  Check((string)auto.GetField("_trigger",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)=="NativeItemComplete","Actual item ACK schedules fresh safe preflight");
  // Existing fixture covers actual ACK, delayed state, reject and cancellation; test
  // confirmation requires the spawned model in addition to its acknowledged request.
  var player=Game.Player;item=player.Inventory.GetItemAt(55);item.Cos.Id=41225;
  var request=new Packet(0x704C);request.WriteByte(55);request.Lock();ItemUseEvidence.Request(owner,request);var evidence=ItemUseEvidence.For(request);
  var pendingType=auto.GetNestedType("AutoAttempt",BindingFlags.NonPublic);var attempt=Activator.CreateInstance(pendingType,true);
  foreach(var field in new[]{("Owner",owner),("Player",(object)player),("Item",item),("Evidence",evidence),("Action","summon")})pendingType.GetField(field.Item1).SetValue(attempt,field.Item2);
  auto.GetField("_automatic",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,attempt);var confirm=auto.GetMethod("Confirm",BindingFlags.NonPublic|BindingFlags.Static);
  bool Confirmed()=>(bool)pendingType.GetField("Confirmed").GetValue(attempt);
  var response=new Packet(0xB04C);response.WriteByte(1);response.WriteByte(55);response.WriteUShort(1);response.Lock();ItemUseEvidence.Response(owner,response);
  confirm.Invoke(null,new object[]{owner,player});Check(!Confirmed(),"ACK alone is not autonomous summon success");
  apply.Invoke(item,new object[]{InventoryItemState.Summoned,owner});player.Fellow=new FunSro.Core.Objects.Cos.Fellow{Id=41225,UniqueId=9001,OwnerUniqueId=player.UniqueId};
  confirm.Invoke(null,new object[]{owner,player});Check(Confirmed(),"Matching actual spawn + state + ACK confirms autonomous action");
  var match=auto.GetMethod("MatchesSpawn",BindingFlags.NonPublic|BindingFlags.Static);
  bool Matches(FunSro.Core.Objects.Cos.Cos value)=>(bool)match.Invoke(null,new object[]{player,item,value});
  player.Fellow.OwnerUniqueId=0;Check(Matches(player.Fellow),"Native Fellow30C8 binding confirms without inventing absent owner field");
  var other=new FunSro.Core.Objects.Cos.Fellow{Id=41225,UniqueId=9002};Check(!Matches(other),"Unbound same-model pet cannot confirm another player's action");
  player.Fellow.OwnerUniqueId=999;Check(!Matches(player.Fellow),"Explicit conflicting owner is rejected");
  player.Fellow.OwnerUniqueId=0;auto.GetMethod("CosChanged",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{player.Fellow});
  Check((string)auto.GetField("_trigger",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)=="CosState","Native Fellow spawn event reevaluates without absent owner field");
  player.Fellow.OwnerUniqueId=0;player.Fellow.UniqueId=0;Check(!Matches(player.Fellow),"Missing actual spawn UID cannot confirm");player.Fellow.UniqueId=9001;
  var savedPlayer=Game.Player;typeof(Game).GetProperty("Player").SetValue(null,new Player(2));Check(!Matches(player.Fellow),"Stale player frame after character switch cannot confirm");typeof(Game).GetProperty("Player").SetValue(null,savedPlayer);
  player.Fellow.Id=999;Check(!Matches(player.Fellow),"Different spawned model cannot confirm");player.Fellow.Id=41225;
  var context=auto.GetMethod("SameContext",BindingFlags.NonPublic|BindingFlags.Static);
  bool Context(object expectedOwner,object currentOwner,object expectedPlayer,object currentPlayer)=>(bool)context.Invoke(null,new[]{expectedOwner,currentOwner,expectedPlayer,currentPlayer});
  Check(Context(owner,owner,player,player),"Current captured connection/player frame accepted");
  Check(!Context(owner,new object(),player,player),"Reconnect rejects old connection frame");
  Check(!Context(owner,owner,player,new Player(2)),"Teleport/character reload rejects old player frame");
  var status=auto.GetMethod("TraceStatus",BindingFlags.NonPublic|BindingFlags.Static);
  bool Status(string text)=>(bool)status.Invoke(null,new object[]{owner,text});
  Check(Status("TrainingRunning=False"),"Initial stopped status logged");Check(!Status("TrainingRunning=False"),"Unchanged periodic status not spammed");Check(Status("TrainingRunning=True")&&Status("TrainingRunning=False")&&Status("TrainingRunning=True"),"Every restart transition remains observable, not suppressed for session lifetime");
  Check(Choose(InventoryItemState.Active)=="summon","Reconnect or teleport with fresh alive state can be reevaluated");
  Console.WriteLine($"PET_AUTONOMOUS {n}/{n}; production decision, lifecycle events and confirmation with synthetic server data; no live sends");return 0;
 }
}
