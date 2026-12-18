using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Network;
using FunSro.Core.Client;
namespace FunSro.Protection.Components.Pet;

public class AutoSummonAttackPet
{
 private static readonly AttackPetRecoveryPolicy Policy=new();
 private sealed class AutoAttempt
 {
  public object Owner; public FunSro.Core.Objects.Player Player; public InventoryItem Item; public ItemUseEvidence.Attempt Evidence;
  public string Action; public bool Confirmed,TerminalLogged;
 }
 private static AutoAttempt _automatic;
 private static string _trigger="Periodic";
 private static readonly object TraceGate=new();
 private static object _traceOwner;
 private static object _statusOwner;
 private static string _lastStatus;
 internal static bool TraceStatus(object owner,string message)
 {lock(TraceGate){if(ReferenceEquals(owner,_statusOwner)&&message==_lastStatus)return false;_statusOwner=owner;_lastStatus=message;Log.Notify("[PetAuto] "+message);return true;}}
 internal static bool SameContext(object expectedOwner,object currentOwner,object expectedPlayer,object currentPlayer)=>expectedOwner!=null&&expectedPlayer!=null&&ReferenceEquals(expectedOwner,currentOwner)&&ReferenceEquals(expectedPlayer,currentPlayer);
 private static readonly System.Collections.Generic.HashSet<string> TraceMessages=new();
 private static bool Trace(object owner,string message)
 {lock(TraceGate){if(!ReferenceEquals(owner,_traceOwner)){_traceOwner=owner;TraceMessages.Clear();}if(!TraceMessages.Add(message))return false;Log.Notify("[PetAuto] "+message);return true;}}
 internal static string Decide(InventoryItemState state,bool summon,bool revive,bool active,bool busy,bool pending,bool revivalMaterial,bool hpMaterial,bool fellow)
 {
  if(!summon&&!revive)return "Disabled";
  if(active||state==InventoryItemState.Summoned)return "AlreadySummoned";
  if(busy)return "Busy";if(pending)return "PendingRequest";
  if(state==InventoryItemState.Dead)return !revive?"ReviveDisabled":!revivalMaterial?"MissingRevivalItem":"revive";
  if(state is not (InventoryItemState.Active or InventoryItemState.Inactive))return "InvalidState";
  if(!summon)return "SummonDisabled";
  return fellow&&!hpMaterial?"MissingHPPotion":"summon";
 }
 private static void Signal(string trigger){System.Threading.Volatile.Write(ref _trigger,trigger);Evaluate();}
 private static void NativeActionCompleted(){Volatile.Write(ref _nextEvaluation,0);Signal("NativeActionComplete");}
 private static void NativeItemCompleted(byte slot){Volatile.Write(ref _nextEvaluation,0);Signal("NativeItemComplete");}
 private static void ObserveState(object owner,InventoryItem item,InventoryItem.ServerState state)
 {
  if(!ReferenceEquals(owner,Kernel.Proxy?.Server)||Game.Player==null||!ReferenceEquals(item,Game.Player.Inventory.GetItemAt(item.Slot)))return;
  Policy.ObserveServerState(owner,item,state);ItemUseEvidence.ReconcilePetRequests(owner,Game.Player);Signal("InventoryState");
 }
 private static void CosChanged(FunSro.Core.Objects.Cos.Cos cos)
 {if(cos!=null&&Game.Player!=null&&(ReferenceEquals(cos,Game.Player.Fellow)||ReferenceEquals(cos,Game.Player.Growth))){ItemUseEvidence.ReconcilePetRequests(Kernel.Proxy?.Server,Game.Player);Signal("CosState");}}
 internal static bool MatchesSpawn(FunSro.Core.Objects.Player player,InventoryItem item,FunSro.Core.Objects.Cos.Cos cos)
 {
  if(!ReferenceEquals(player,Game.Player)||!ReferenceEquals(item,player.Inventory.GetItemAt(item.Slot))||cos==null||cos.UniqueId==0||cos.Id!=item.Cos.Id)return false;
  if(item.Record.IsFellowPet)
   // Native30C8 assigns Fellow to this player's member; Fellow.Deserialize has no owner field.
   return ReferenceEquals(player.Fellow,cos)&&(cos.OwnerUniqueId==0||cos.OwnerUniqueId==player.UniqueId);
  return ReferenceEquals(player.Growth,cos)&&cos.OwnerUniqueId==player.UniqueId;
 }
 private static void Confirm(object server,FunSro.Core.Objects.Player player)
 {
  var pending=_automatic;if(pending==null)return;
  if(!ReferenceEquals(pending.Owner,server)||!ReferenceEquals(pending.Player,player)){_automatic=null;return;}
  if(pending.Evidence.Outcome==ItemUseOutcome.Rejected&&!pending.TerminalLogged)
  {pending.TerminalLogged=true;Log.Notify($"[PetAuto] Skipped: reason={pending.Action}Rejected; failureDetailHex={pending.Evidence.FailureDetailHex??"unavailable"}; no retry");}
  if(pending.Action!="summon"||pending.Confirmed)return;
  var state=pending.Item.CaptureServerState();var cos=pending.Item.Record.IsFellowPet?(FunSro.Core.Objects.Cos.Cos)player.Fellow:player.Growth;
  if(state.State==InventoryItemState.Summoned&&MatchesSpawn(player,pending.Item,cos))
  {pending.Confirmed=true;Log.Notify($"[PetAuto] Summon confirmed; slot={pending.Item.Slot}; item={pending.Item.ItemId}; uid={cos.UniqueId}; model={cos.Id}; stateRevision={state.Revision}; actualSpawn=true");}
 }

 private static readonly FellowRevivalGate RevivalGate=new();
 internal static bool CanSubmitWhile(bool inAction,bool pendingItemUse)=>!inAction&&!pendingItemUse;
 internal static bool MaterialsAvailable(string action,bool fellow,bool revival,bool hp)=>action=="revive"?revival:!fellow||hp;
 internal static Packet BuildUsePacket(byte slot,int tid,bool modern,byte? destination)
 {
  var packet=new Packet(0x704C);packet.WriteByte(slot);
  if(modern)packet.WriteInt(tid);else packet.WriteUShort(tid);
  if(destination.HasValue)packet.WriteByte(destination.Value);
  return packet;
 }
 private static readonly object CancellationGate=new();
 private static CancellationTokenSource _cancellation=new();
 private static long _nextEvaluation;
 private static string _lastBlock;
 private static object _lastBlockOwner;
 internal static bool CanRecover(bool current,LifeState life,bool sorting)=>current&&life!=LifeState.Dead&&!sorting;
 private static void Block(object owner,string reason)
 {if(ReferenceEquals(owner,_lastBlockOwner)&&_lastBlock==reason)return;_lastBlockOwner=owner;_lastBlock=reason;Log.Notify("[PetAuto] Skipped: reason="+reason);}
 private static int _busy,_generation,_initialized;
 public static void Initialize()
 {
  if(Interlocked.Exchange(ref _initialized,1)!=0)return;
  EventManager.SubscribeEvent("OnTick",Evaluate);
  EventManager.SubscribeEvent("OnStartBot",()=>Signal("BotStarted"));
  EventManager.SubscribeEvent("OnPlayerExitAction",NativeActionCompleted);
  EventManager.SubscribeEvent("OnUseItem",new Action<byte>(NativeItemCompleted));
  EventManager.SubscribeEvent("OnKillSelectedEnemy",()=>Signal("Kill"));
  EventManager.SubscribeEvent("OnLoadCharacter",()=>Signal("CharacterReady"));
  EventManager.SubscribeEvent("OnTeleportComplete",()=>Signal("TeleportComplete"));
  EventManager.SubscribeEvent("OnTerminateFellow",()=>Signal("FellowDespawn"));
  EventManager.SubscribeEvent("OnSummonCos",new Action<FunSro.Core.Objects.Cos.Cos>(CosChanged));
  EventManager.SubscribeEvent("OnTerminateCos",new Action<FunSro.Core.Objects.Cos.Cos>(CosChanged));
  EventManager.SubscribeEvent("OnPetInventoryState",new Action<object,InventoryItem,InventoryItem.ServerState>(ObserveState));
  EventManager.SubscribeEvent("OnStopBot",Cancel);
  EventManager.SubscribeEvent("OnAgentServerDisconnected",Cancel);
  EventManager.SubscribeEvent("OnTeleportStart",Cancel);
 }
 private static void Cancel()
 {
  Interlocked.Increment(ref _generation);
  // Existing task owns the old token; cancellation is checked again inside the native sender.
  lock(CancellationGate) { var previous=_cancellation; _cancellation=new CancellationTokenSource(); previous.Cancel(); previous.Dispose(); }
 }
 internal static void Evaluate()
 {
  if(Kernel.OfflineMode||!Game.Ready||Game.Player==null)return;
  ItemUseEvidence.ReconcilePetRequests(Kernel.Proxy?.Server,Game.Player);
  Confirm(Kernel.Proxy?.Server,Game.Player);
  var enabled=PlayerConfig.Get<bool>("FunSro.Protection.checkAutoSummonAttackPet");var reviveEnabled=PlayerConfig.Get<bool>("FunSro.Protection.checkReviveAttackPet");
  TraceStatus(Kernel.Proxy?.Server,$"Enabled={enabled}; AutoRevive={reviveEnabled}; TrainingRunning={Kernel.Bot?.Running==true}");
  if(Kernel.Bot?.Running!=true||(!enabled&&!reviveEnabled))return;
  var now=Environment.TickCount64;if(now<Volatile.Read(ref _nextEvaluation))return;
  if(Interlocked.CompareExchange(ref _busy,1,0)!=0)return;
  Volatile.Write(ref _nextEvaluation,now+1000);
  var player=Game.Player;var proxy=Kernel.Proxy;var server=proxy?.Server;var generation=Volatile.Read(ref _generation);var trigger=Interlocked.Exchange(ref _trigger,"Periodic");CancellationToken cancellation;lock(CancellationGate)cancellation=_cancellation.Token;
  _=Task.Run(()=>
  {
   try
   {
    bool Current()=>!cancellation.IsCancellationRequested&&generation==Volatile.Read(ref _generation)&&Game.Ready&&Kernel.Bot?.Running==true
       &&ReferenceEquals(player,Game.Player)&&ReferenceEquals(proxy,Kernel.Proxy)&&server!=null&&ReferenceEquals(server,Kernel.Proxy?.Server)&&server.IsConnected;
    if(!CanRecover(Current(),player.State.LifeState,player.Inventory.IsSorting))return;
    foreach(var observed in player.Inventory.GetNormalPartItems())
     if(observed.Record.IsFellowPet||observed.Record.IsGrowthPet) Policy.ObserveServerState(server,observed,observed.CaptureServerState());
    if(!SameContext(server,Kernel.Proxy?.Server,player,Game.Player))return;
    Confirm(server,player);
    if(player.Growth!=null||player.Fellow!=null){Trace(server,"Skipped: reason=AlreadySummoned");return;}
    if(player.InAction||PacketManager.HasPendingAction(server)){Block(server,"Character action still active; waiting for native completion.");return;}
    foreach(var item in player.Inventory.GetNormalPartItems().OrderByDescending(p=>p.Record.IsFellowPet))
    {
     var itemId=item.ItemId;var record=item.Record;if(!record.IsFellowPet&&!record.IsGrowthPet)continue;
     var state=item.CaptureServerState();
     if(ItemUseEvidence.PetAutomationSuspended(server,item.Slot,item.ItemId))
     {Block(server,$"Pet automation suspended for this session; slot={item.Slot}; item={item.ItemId}; preference unchanged.");continue;}
     Policy.ObserveServerState(server,item,state);
     string action=state.State==InventoryItemState.Dead?"revive":"summon";
     var supply=action=="revive" ? player.Inventory.GetItem(p=>p.Record.IsCosRevivalPotion
       &&(!record.IsFellowPet||(p.Record.CodeName.StartsWith("ITEM_PET2_GOODS_REVIVAL_")&&item.Cos.Level>=p.Record.ReqLevel1&&item.Cos.Level<=p.Record.ReqLevel2))) : null;
     var choice=Decide(state.State,enabled,reviveEnabled,false,player.InAction,false,supply!=null,player.Inventory.GetItem(p=>p.Record.IsFellowHpPotion)!=null,record.IsFellowPet);
     if(choice is not ("revive" or "summon")){Trace(server,$"Skipped: reason={choice}; slot={item.Slot}; State={state.State}");continue;}
     action=choice;
     var used=action=="revive"?supply:item;
     if(ItemUseEvidence.BlocksPetRecovery(server,player,used.Slot))
     {
      if(Trace(server,$"Skipped: reason=PendingRequest; slot={item.Slot}; State={state.State}"))
       Log.Notify($"[PetRecovery] blocked; generation={generation}; player={player.UniqueId}; sourceSlot={used.Slot}; {ItemUseEvidence.DescribePending(server)}");
      continue;
     }
     if(action=="summon"&&Policy.SummonWait(server,item.Slot,item.ItemId)>0)
     {Block(server,"Summoning sickness cooldown; waiting for 30-second spacing, no request sent.");continue;}
     if(action=="summon"&&!RevivalGate.AllowSummon(server,item,state,out var blocked)){Block(server,blocked+"; slot="+item.Slot);continue;}
     if(action=="summon"&&_automatic?.Action=="revive"&&!_automatic.Confirmed&&ReferenceEquals(_automatic.Item,item))
     {_automatic.Confirmed=true;Log.Notify($"[PetAuto] Revive confirmed; slot={item.Slot}; State={state.State}; revision={state.Revision}");}
     if(!Current()||!ReferenceEquals(item,player.Inventory.GetItemAt(item.Slot)))return;
     var sourceItemId=used.ItemId;
     var packet=BuildUsePacket(used.Slot,used.Record.Tid,Game.ClientType>GameClientType.Vietnam,action=="revive"?item.Slot:(byte?)null);
     var callback=new AwaitCallback(response=>
     {
      var outcome=ItemUseEvidence.For(packet)?.Outcome;
      return outcome is ItemUseOutcome.Acknowledged or ItemUseOutcome.Rejected ? AwaitCallbackResult.Success:AwaitCallbackResult.ConditionFailed;
     },0xB04C);
     if(action=="summon")ItemUseEvidence.TracePetUse(packet,item);
     // State updater uses the same item lock. Do not submit a decision built from a stale state.
     lock(item)
     {
      if(item.CaptureServerState()!=state||item.ItemId!=itemId||used.ItemId!=sourceItemId||used.Amount<1||!Current()||!ReferenceEquals(item,player.Inventory.GetItemAt(item.Slot))
         ||!ReferenceEquals(used,player.Inventory.GetItemAt(used.Slot)))return;
      if(!PlayerConfig.Get<bool>(action=="revive"?"FunSro.Protection.checkReviveAttackPet":"FunSro.Protection.checkAutoSummonAttackPet"))return;
      if(!PacketManager.SendObservedItemUse(packet,proxy,server,callback,player,cancellation,
         ()=>CanSubmitWhile(player.InAction,ItemUseEvidence.BlocksPetRecovery(server,player,used.Slot))
             &&!PacketManager.HasPendingAction(server)&&Policy.Reserve(server,item.Slot,item.ItemId,(int)state.State,action)))return;
      var submitted=ItemUseEvidence.For(packet);
      if(action=="revive")RevivalGate.Track(server,item,state.Revision,submitted);
      _automatic=new AutoAttempt{Owner=server,Player=player,Item=item,Evidence=submitted,Action=action};
      Log.Notify($"[PetAuto] Fellow detected: {record.GetRealName()}; State={state.State}; Summoned=false; Decision={action}; trigger={trigger}; slot={item.Slot}");
      Log.Notify($"[PetAuto] {action} request sent automatically; tick={submitted?.SubmittedTick}");
      Log.Notify($"[PetRecovery] {action} submitted; request=704C; response=B04C; sourceSlot={used.Slot}; petSlot={item.Slot}; item={item.ItemId}; model={item.Cos.Id}; level={item.Cos.Level}; state={state.State}; revision={state.Revision}; stateTick={state.Tick}; requestTick={submitted?.SubmittedTick}; no retry on unchanged state.");
     }
     callback.AwaitResponseAsync(500,cancellation).GetAwaiter().GetResult();
     var result=ItemUseEvidence.For(packet);
     Log.Notify($"[PetRecovery] {action} submission outcome={result?.Outcome}; failureDetailHex={result?.FailureDetailHex??"unavailable"}; completedTick={result?.CompletedTick}; awaiting actual pet state, not assuming spawn.");
     // A send result is not proof of revival/spawn. Next tick requires changed server state.
     return;
    }
   }
   catch(OperationCanceledException) { /* Stop/disconnect cancels the bounded wait. */ }
   catch(Exception ex){Log.Error("[PetRecovery] "+ex.GetType().Name+": "+ex.Message);}
   finally{Volatile.Write(ref _busy,0);}
  });
 }
}
