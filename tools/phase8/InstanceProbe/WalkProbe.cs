using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Components.Scripting;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Objects.Inventory;
using FunSro.Core.Network;

namespace InstanceProbe;
internal static class WalkProbe
{
    public static int PetPickupReceipts()
    {
        _checks = 0;
        Kernel.OfflineMode = true;
        const uint pet = 101;
        const uint drop = 202;
        var match = typeof(Cos).GetMethod("MatchPickupResponse", BindingFlags.Static | BindingFlags.NonPublic);
        string Match(Packet packet) => (string)match.Invoke(null, new object[] { packet, pet, drop });

        Packet Receipt(InventoryOperation operation, uint actor, byte slot)
        {
            var packet = new Packet(0xB034);
            packet.WriteByte(1);
            packet.WriteByte(operation);
            packet.WriteUInt(actor);
            packet.WriteByte(slot);
            packet.WriteUInt(1234);
            packet.Lock();
            return packet;
        }

        Packet Action(uint actor, uint groundItem)
        {
            var packet = new Packet(0xB0C5);
            packet.WriteByte(1);
            packet.WriteByte(CosCommand.Pickup);
            packet.WriteUInt(actor);
            packet.WriteUInt(groundItem);
            packet.Lock();
            return packet;
        }

        Check(Match(Receipt(InventoryOperation.SP_PICK_ITEM_COS, pet, 3))?.Contains("ground UID absent") == true,
            "Native pet-bag receipt matches pet without inventing a ground UID");
        Check(Match(Receipt(InventoryOperation.SP_PICK_ITEM_BY_OTHER, pet, 5))?.Contains("SP_PICK_ITEM_BY_OTHER") == true,
            "Inventory credit from the same pet remains supported");
        Check(Match(Receipt(InventoryOperation.SP_PICK_ITEM_COS, pet, 0xFE))?.Contains("GoldCredit") == true,
            "Gold credit is distinct from a bag item");
        Check(Match(Receipt(InventoryOperation.SP_PICK_ITEM_COS, pet + 1, 3)) == null
            && Match(Receipt(InventoryOperation.SP_PICK_ITEM_BY_OTHER, pet + 1, 5)) == null,
            "Another pet or party picker cannot satisfy the callback");
        Check(Match(Receipt(InventoryOperation.SP_PICK_ITEM, pet, 3)) == null,
            "Character inventory pickup cannot satisfy the pet callback");
        Check(Match(Action(pet, drop)) != null && Match(Action(pet, drop + 1)) == null
            && Match(Action(pet + 1, drop)) == null, "Action acknowledgement requires matching pet and ground UID");

        var unattributedError = new Packet(0xB0C5);
        unattributedError.WriteByte(2);
        unattributedError.WriteByte(CosCommand.Pickup);
        unattributedError.WriteUShort(3);
        unattributedError.Lock();
        Check(Match(unattributedError) == null, "Disappeared or stolen without identifiers is not a successful pickup");

        var truncated = new Packet(0xB034);
        truncated.WriteByte(1);
        truncated.Lock();
        Check(Match(truncated) == null, "Truncated receipt is ignored");

        var callback = new AwaitCallback(null, 0xB034);
        callback.AwaitResponseAsync(25).GetAwaiter().GetResult();
        Check(callback.HasTimedOut && callback.IsClosed && !callback.IsCompleted,
            "An unanswered inventory callback closes without reporting success");
        VerifyPetPickupLease();
        Console.WriteLine($"PET_PICKUP_RECEIPTS {_checks}/{_checks}");
        return 0;
    }

    private static void VerifyPetPickupLease()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        socket.Connect(listener.LocalEndpoint);
        using var peer = listener.AcceptSocket();
        var server = new Server();
        typeof(Server).BaseType.GetField("_socket", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(server, socket);
        var proxy = new Proxy();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, server);
        Kernel.Proxy = proxy;

        var position = new Position(20059, 1009, 997, -460);
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        Game.ReferenceManager.CharacterData[1] = new FunSro.Core.Client.ReferenceObjects.RefObjChar();
        Game.ReferenceManager.ItemData[1] = new FunSro.Core.Client.ReferenceObjects.RefObjItem { CodeName = "TEST_DROP" };
        var pet = new SilentPickupPet { Inventory = new InventoryItemCollection(56) };
        pet.Movement.Source = position;
        var player = new Player(1) { AbilityPet = pet };
        player.Movement.Source = position;
        typeof(Game).GetProperty("Player").SetValue(null, player);
        typeof(Game).GetProperty("Ready").SetValue(null, true);
        typeof(Game).GetProperty("Party").SetValue(null, new FunSro.Core.Objects.Party.Party());
        var entities = (List<FunSro.Core.Objects.Spawn.SpawnedEntity>)typeof(SpawnManager)
            .GetField("_entities", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

        FunSro.Core.Objects.Spawn.SpawnedItem Spawn(uint uid = 202)
        {
            var item = new FunSro.Core.Objects.Spawn.SpawnedItem { Id = 1, UniqueId = uid };
            item.Movement.Source = position;
            typeof(FunSro.Core.Objects.Spawn.SpawnedEntity)
                .GetField("_lastCollisionTick", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(item, Kernel.TickCount);
            return item;
        }

        entities.Add(Spawn());
        PickupManager.RunAbilityPet(position);
        PickupManager.RunAbilityPet(position);
        Check(pet.Calls == 1 && PickupManager.RunningAbilityPetPickup,
            "One outstanding pet request holds the lease without blocking the caller");
        pet.Reply.SetResult(false);
        Check(SpinWait.SpinUntil(() => !PickupManager.RunningAbilityPetPickup, 2000),
            "A no-response result releases the actual pickup lease");
        PickupManager.RunAbilityPet(position);
        Check(pet.Calls == 1 && ReferenceEquals(player.AbilityPet, pet),
            "The same live spawn is not retried or treated as a failed summon");

        entities.Clear();
        entities.Add(Spawn());
        PickupManager.RunAbilityPet(position);
        Check(pet.Calls == 1 && !PickupManager.RunningAbilityPetPickup,
            "Recreated spawn with the same unresolved ground UID cannot resend");
        entities.Clear();
        entities.Add(Spawn(203));
        PickupManager.RunAbilityPet(position);
        Check(pet.Calls == 2 && !PickupManager.RunningAbilityPetPickup,
            "A different ground UID is independently eligible after timeout");
    }

    private sealed class SilentPickupPet : Ability
    {
        public int Calls;
        public TaskCompletionSource<bool> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<bool> PickupAsync(uint itemUniqueId)
        {
            Calls++;
            return Reply.Task;
        }
    }

    public static int DailyUnifiedRecovery(string botDirectory)
    {
        _checks = 0;
        Kernel.OfflineMode = true;
        var training = Assembly.LoadFrom(Path.Combine(botDirectory, "FunSro.Training.dll"));
        var resume = training.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true)
            .GetMethod("CanResumeCorrectedWalk", BindingFlags.Static | BindingFlags.NonPublic);
        bool Resume(string failure, bool stopped, long sequence, int attempts = 1, int limit = 1)
            => (bool)resume.Invoke(null, new object[] { failure, stopped, sequence, 4L, attempts, limit });
        Check(Resume("ServerPositionCorrection", true, 5), "Fresh corrected stop permits one local preflight");
        Check(!Resume("ServerPositionCorrection", false, 5), "Moving or unverified correction cannot replan");
        Check(!Resume("ServerPositionCorrection", true, 4), "An earlier stop cannot be reused");
        Check(!Resume("ServerPositionCorrection", true, 5, 2) && !Resume("ServerPositionCorrection", true, 5, limit: 0),
            "Correction budget is enforced");
        Check(!Resume("MoveNotAcknowledged", true, 5), "Unknown movement acknowledgement cannot cause a blind retry");
        var position = new Position(20059, 1009, 997, -460);
        var session = new object();
        var stopped = new WaypointPositions.Sample(5, 10000, position, session) { Origin = "B023StopPosition" };
        Check(WaypointPositions.CanRecover(stopped, session, 10001, true, true), "Native stop is fresh");
        Check(!WaypointPositions.CanRecover(stopped, session, 10001, false, true)
            && !WaypointPositions.CanRecover(stopped, new object(), 10001, true, true)
            && !WaypointPositions.CanRecover(stopped, session, 13001, true, true),
            "Stop, disconnect or stale evidence denies recovery");
        Check(!WaypointPositions.CanRecover(stopped, session, 10001, true, true,
            new WaypointPositions.Sample(6, 10001, position, session)), "Newer accepted movement blocks recovery");
        typeof(ScriptManager).GetProperty("LastMovementFailure").SetValue(null, "ServerPositionCorrection");
        ScriptManager.Load(new[] { "move 1009 997 -460 91 78" });
        Check(ScriptManager.LastMovementFailure == null, "Loading a new walk clears the previous failure");
        var pickup = typeof(PickupManager).GetMethod("CanPickUpKind", BindingFlags.Static | BindingFlags.NonPublic);
        bool Pick(bool gold, bool goldEnabled, bool full, bool characterOnly = false)
            => (bool)pickup.Invoke(null, new object[] { gold, goldEnabled, full, characterOnly });
        Check(Pick(false, false, false) && !Pick(false, true, true), "Item eligibility is independent of gold and respects capacity");
        Check(Pick(true, true, true) && !Pick(true, false, false) && !Pick(true, true, false, true),
            "Gold gate is independent of bag capacity and respects the configured picker");
        Console.WriteLine($"DAILY_UNIFIED_RECOVERY {_checks}/{_checks}");
        return 0;
    }

    public static int NativeSequence()
    {
        _checks=0;Kernel.OfflineMode=true;
        Check(WaypointProgress.UseNativeProgress(true,false,false),"Validated native routes do not require per-step arrival packet");
        Check(!WaypointProgress.UseNativeProgress(true,false,true),"Explicit strict-evidence preference remains authoritative");
        Check(!WaypointProgress.UseNativeProgress(false,false,false),"Legacy town script mode unchanged");
        var session=new object();var a=new Position(1000,1000);
        for(int n=0;n<3;n++) {var b=new Position(a.X+5,a.Y);var mid=new Position(a.X+2,a.Y);var p=new WaypointProgress(a,b,0,0);
            Check(p.ObserveCompatibility(100,mid,null,session,true,true,false,true)=="Waiting","Native sequence step "+n+" observes intermediate model progress");
            Check(p.ObserveCompatibility(200,b,null,session,false,true,false,true)=="EstimatedStepComplete","Native sequence step "+n+" advances explicitly estimated, no final packet");a=b;}
        var start=new Position(1000,1000);var target=new Position(1005,1000);var progress=new WaypointProgress(start,target,0,0);
        Check(progress.ObserveCompatibility(200,target,null,session,false,true,false,true)=="EstimatedProgressUnobserved","Timer-only jump without intermediate progress rejected");
        Check(new WaypointProgress(start,target,0,0).ObserveCompatibility(100,start,null,session,true,false,false,true)=="Interrupted","Stop immediately invalidates native observation");
        Check(new WaypointProgress(start,target,0,0).ObserveCompatibility(15100,start,null,session,true,true,false,true)=="StuckOrMissingEngineProgress","No estimated progress halts without retry");
        var correction=new WaypointPositions.Sample(1,100,new Position(1002,1006),session){Origin="B023StopPosition"};
        Check(new WaypointProgress(start,target,0,0).ObserveCompatibility(200,start,correction,session,false,true,false,true)=="ServerPositionCorrection","Actual divergent correction stops old route");
        Check(WaypointProgress.ClassifyFailure("StuckOrMissingEngineProgress",null,0,200)=="PositionEvidenceUnavailable","Missing engine progress without source is not an obstacle");
        Check(WaypointProgress.ClassifyFailure("StuckOrMissingEngineProgress",correction,0,200)=="NoObservedServerProgress","Fresh native correction remains eligible for existing gated recovery evaluation");
        Game.ReferenceManager=new FunSro.Core.Client.ReferenceManager();var player=new Player(123);typeof(Game).GetProperty("Player").SetValue(null,player);typeof(Game).GetProperty("Ready").SetValue(null,true);Kernel.Bot=new Bot();ScriptManager.Initialize();
        var old=ScriptManager.CommandHandlers.ToArray();var fixture=new MoveFixture();fixture.Release.Set();ScriptManager.CommandHandlers.Clear();ScriptManager.CommandHandlers.Add(fixture);
        var cmd=FormattableString.Invariant($"move {target.XOffset} {target.YOffset} 0 {target.Region.X} {target.Region.Y}");player.Movement.Source=start;
        ScriptManager.Load(new[]{cmd,cmd,cmd});ScriptManager.RunScript(false,true,true);
        Check(fixture.Calls==3&&ScriptManager.LastRunSucceeded&&!ScriptManager.Running,"Actual script loop advances three synthetic handlers and releases lease");
        var stopFixture=new StopSequenceFixture();ScriptManager.CommandHandlers.Clear();ScriptManager.CommandHandlers.Add(stopFixture);ScriptManager.Load(new[]{cmd,cmd,cmd});ScriptManager.RunScript(false,true,true);
        Check(stopFixture.Calls==1&&!ScriptManager.LastRunSucceeded&&!ScriptManager.Running,"Actual Stop after first handler sends no later waypoint and releases lease");
        ScriptManager.CommandHandlers.Clear();foreach(var h in old)ScriptManager.CommandHandlers.Add(h);typeof(Game).GetProperty("Ready").SetValue(null,false);
        Console.WriteLine("NATIVE_SEQUENCE_PASS "+_checks+"/"+_checks+"; synthetic no transport/physical arrival proof");return 0;
    }
    private sealed class StopSequenceFixture:IScriptCommand {
        public string Name=>"move";public bool IsBusy=>false;public Dictionary<string,string> Arguments=>new();public int Calls;
        public bool Execute(string[] args){Calls++;ScriptManager.Stop();return true;}public void Stop(){}
    }
    public static int FieldBoundary()
    {
        _checks=0;
        var a=new Position(-8680,-766){ZOffset=-432};var b=new Position(-8680,-774){ZOffset=-432};
        var mid=new Position(-8680,-770){ZOffset=-432};var session=new object();
        var command=FormattableString.Invariant($"move {b.XOffset} {b.YOffset} {b.ZOffset} {b.Region.X} {b.Region.Y}");
        Check(a.Region.Id!=b.Region.Id && ScriptManager.ValidateCompatibilityTrial(new[]{command},a),"Short adjacent field boundary is eligible for subsequent native segment validation");
        var p=new WaypointProgress(a,b,0,0);
        Check(p.ObserveCompatibility(100,mid,new WaypointPositions.Sample(1,90,mid,session),session,true,true,false,true)=="Waiting","Server source and model may move into adjacent destination field");
        Check(p.ObserveCompatibility(200,b,null,session,false,true,false,true)=="EstimatedStepComplete","Boundary completion remains explicitly estimated");
        var server = new Position(-8640, -740) { ZOffset = -432.6f };
        var goal = new Position(-8690, -820) { ZOffset = -432.4f };
        var oldOrigin = new Position(-8680, -750) { ZOffset = -432.4f };
        var receipt = new WaypointPositions.Sample(8, 100, server, session) { Origin = "B021Source" };
        Check(new WaypointProgress(oldOrigin, goal, 6, 0)
            .ObserveCompatibility(100, server, receipt, session, true, true, false, true) == "ServerPositionCorrection",
            "Old corridor rejects the Baghdad receipt");
        var rebased = new WaypointProgress(server, goal, receipt.Sequence, 100);
        var midway = new Position(-8665, -780) { ZOffset = -432.5f };
        Check(rebased.ObserveCompatibility(200, midway, receipt, session, true, true, false, true) == "Waiting"
            && rebased.ObserveCompatibility(300, goal, receipt, session, false, true, false, true) == "EstimatedStepComplete",
            "Rebased Baghdad crossing does not promote B021 to physical arrival");
        Console.WriteLine($"PASS field-boundary {_checks} checks; no network or physical arrival claims");return 0;
    }
    public static int Compatibility()
    {
        _checks = 0;
        var start = new Position(-8680, -750) { ZOffset = -432 };
        var goal = new Position(-8670, -750) { ZOffset = -432 };
        var mid = new Position(-8675, -750) { ZOffset = -432 };
        var session = new object();
        WaypointProgress New() => new(start, goal, 0, 0);
        var p = New();
        Check(p.ObserveCompatibility(100, mid, null, session, true, true, false, true) == "Waiting", "Native estimated motion without per-step source remains provisional");
        Check(p.ObserveCompatibility(200, goal, null, session, false, true, false, true) == "EstimatedStepComplete", "Estimated completion explicitly differs from Arrived");
        Check(New().ObserveCompatibility(200, goal, null, session, false, true, false, true) == "EstimatedProgressUnobserved", "Timer destination snap alone cannot complete step");
        Check(New().ObserveCompatibility(16000, start, null, session, true, true, false, true) == "StuckOrMissingEngineProgress", "No model progress bounded, not claimed physical obstacle");
        Check(New().ObserveCompatibility(100, mid, null, session, true, false, false, true) == "Interrupted", "Stop cancels observation");
        Check(New().ObserveCompatibility(100, mid, null, session, true, true, true, true) == "MovementRedirected", "Redirect invalidates queue");
        Check(New().ObserveCompatibility(100, mid, null, session, true, true, false, false) == "MoveNotAcknowledged", "Matching acceptance required");
        var correction = new WaypointPositions.Sample(1, 90, new Position(-8675,-740){ZOffset=-432}, session);
        Check(New().ObserveCompatibility(100, mid, correction, session, true, true, false, true) == "ServerPositionCorrection", "Off-corridor actual correction stops old route");
        Check(New().ObserveCompatibility(4000, mid, correction, session, true, true, false, true) == "UnusablePositionCorrection", "Delayed correction fails safe");
        Check(New().ObserveCompatibility(100, mid, correction with {Session=new object()}, session, true, true, false, true) == "UnusablePositionCorrection", "Wrong-session sample rejected");
        Check(New().ObserveCompatibility(100, goal, correction with {Position=goal}, session, false, true, false, true) == "Arrived", "Fresh server source distinguished from estimate");
        var command = FormattableString.Invariant($"move {goal.XOffset} {goal.YOffset} {goal.ZOffset} {goal.Region.X} {goal.Region.Y}");
        Check(ScriptManager.ValidateCompatibilityTrial(new[]{command}, start), "Short same-region trial accepted");
        Check(!ScriptManager.ValidateCompatibilityTrial(new[]{"teleport STORE_SD_GATE1 248"},start), "Teleport and item commands refused");
        Check(!ScriptManager.ValidateCompatibilityTrial(Enumerable.Repeat(command,6).ToArray(),start), "More than five commands refused");
        Check(!ScriptManager.ValidateCompatibilityTrial(new[]{"move NaN 0 0 89 88"},start), "Invalid numeric input refused");
        Check(!ScriptManager.ExperimentalMovementCompatibility, "Default compatibility disabled");
        Check(!WaypointPositions.CanRecover(correction,session,100,true,true), "Estimate/correction cannot authorize recovery without existing stopped provenance");
        string Command(Position pos) => FormattableString.Invariant($"move {pos.XOffset} {pos.YOffset} {pos.ZOffset} {pos.Region.X} {pos.Region.Y}");
        var far = new Position(start.X + 21, start.Y){ZOffset=start.ZOffset};
        Check(!ScriptManager.ValidateCompatibilityTrial(new[]{Command(far)},start), "Segment over20m refused");
        var twenty = new Position(start.X + 20,start.Y){ZOffset=start.ZOffset};
        Check(!ScriptManager.ValidateCompatibilityTrial(new[]{Command(twenty),Command(start),Command(twenty),Command(start)},start), "Total over60m refused");
        Check(!ScriptManager.ValidateCompatibilityTrial(new[]{"move 10 10 0 90 88"},start), "Nonlocal region target refused");
        Check(New().Observe(16000,null,false,true,false) != "Arrived", "Strict mode cannot promote engine estimates");
        for (var i=0;i<3;i++)
        {
            var stepStart = new Position(start.X+i*5,start.Y){ZOffset=start.ZOffset};
            var stepEnd = new Position(start.X+(i+1)*5,start.Y){ZOffset=start.ZOffset};
            var stepMid = new Position(stepStart.X+2,stepStart.Y){ZOffset=start.ZOffset};
            var step = new WaypointProgress(stepStart,stepEnd,0,0);
            step.ObserveCompatibility(100,stepMid,null,session,true,true,false,true);
            Check(step.ObserveCompatibility(200,stepEnd,null,session,false,true,false,true)=="EstimatedStepComplete", "Synthetic consecutive step remains estimated " + (i+1));
        }
        Console.WriteLine($"PASS movement compatibility {_checks} checks; synthetic only, no live sends");
        return 0;
    }
    public static int Recovery()
    {
        _checks=0; var session=new object();var p=new Position(-8642.2f,-743.5f){ZOffset=-432.6435f};
        var stopped=new WaypointPositions.Sample(5,1000,p,session){Origin="B023StopPosition"};
        Check(WaypointPositions.CanRecover(stopped,session,1200,true,true),"Fresh authoritative stopped source permits recovery eligibility");
        Check(!WaypointPositions.CanRecover(stopped,session,5000,true,true),"Delayed source cannot initiate recovery");
        Check(!WaypointPositions.CanRecover(stopped,new object(),1200,true,true),"Different session cannot recover old route");
        Check(!WaypointPositions.CanRecover(stopped,session,1200,false,true),"Stop cancels recovery eligibility");
        Check(!WaypointPositions.CanRecover(stopped,session,1200,true,false),"Moving actor cannot recover concurrently");
        Check(!WaypointPositions.CanRecover(stopped,session,1200,true,true,new WaypointPositions.Sample(6,1100,p,session)),"New movement acceptance invalidates older stopped fix even after local timer ends");
        Check(!WaypointPositions.CanRecover(null,session,1200,true,true),"Missing source cannot be called an obstacle");
        Check(!WaypointPositions.CanRecover(stopped with {Origin="B021Source"},session,1200,true,true),"Movement-start source does not prove stopped position");
        Check(!WaypointPositions.CanRecover(stopped with {Tick=2000},session,1200,true,true),"Future source rejected");
        Check(!WaypointPositions.CanRecover(stopped with {Position=new Position(float.NaN,0)},session,1200,true,true),"Invalid coordinates rejected");
        Check(WaypointProgress.ClassifyFailure("StuckOrMissingServerProgress",null,4,1200)=="PositionEvidenceUnavailable","Missing evidence has explicit non-obstacle classification");
        Check(WaypointProgress.ClassifyFailure("StuckOrMissingServerProgress",stopped,4,1200)=="NoObservedServerProgress","Fresh source distinguishes no observed progress from missing telemetry");
        Check(WaypointProgress.ClassifyFailure("WaypointTimeout",stopped,5,1200)=="PositionEvidenceUnavailable","Old sequence cannot enable recovery");
        Check(WaypointProgress.ClassifyFailure("Interrupted",stopped,4,1200)=="Interrupted","Cancellation preserved without obstacle inference");
        Console.WriteLine($"ADAPTIVE_RECOVERY_PASS checks={_checks}; Offline source gates only; native geometry tested separately");return 0;
    }
    public static int Protocol()
    {
        _checks = 0; Kernel.OfflineMode = true;
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 123 };
        player.State.RunSpeed = 100; player.State.WalkSpeed = 100;
        var source = new Position(-8650,-740) { ZOffset = -432.64346f };
        var target = new Position(-8680,-750) { ZOffset = -432 };
        var correction = new Position(-8655,-742) { ZOffset = -432.64f };
        player.SetSource(source); typeof(Game).GetProperty("Player").SetValue(null,player);
        var handler = typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Entity.EntityUpdateMovementResponse",true);
        void Move(Position? from)
        {
            var packet = new Packet(0xB021); packet.WriteUInt(player.UniqueId); packet.WriteBool(true);
            packet.WriteUShort(target.Region); packet.WriteShort(target.XOffset); packet.WriteShort(target.ZOffset); packet.WriteShort(target.YOffset);
            packet.WriteBool(from.HasValue);
            if(from is Position p){packet.WriteUShort(p.Region);packet.WriteShort(p.XOffset*10);packet.WriteFloat(p.ZOffset);packet.WriteShort(p.YOffset*10);}
            packet.Lock(); handler.GetMethod("Invoke").Invoke(Activator.CreateInstance(handler),new object[]{packet});
        }
        Move(source);
        var first = WaypointPositions.Read(player,Kernel.Proxy);
        Check(first != null && first.Position.DistanceTo(source)<.01,"Real B021 parser reads optional source with source-specific coordinate scaling");
        Check(WaypointPositions.ReadDestination(player,Kernel.Proxy).Position.DistanceTo(target)<.01,"Real B021 parser reads separate destination");
        Check(player.Movement.Moving,"B021 destination initiates native engine movement, not arrival");
        player.Update(20000);
        Check(!player.Movement.Moving && player.Position.DistanceTo(target)<.01,"Native dead reckoning reaches local predicted destination without final packet");
        Check(ReferenceEquals(first,WaypointPositions.Read(player,Kernel.Proxy)),"Interpolation does not create server-source evidence");
        Move(null);
        Check(ReferenceEquals(first,WaypointPositions.Read(player,Kernel.Proxy)),"B021 without source retains previous source; it is not a new arrival fix");
        Check(WaypointProgress.CheckVerification(first,first.Sequence,Environment.TickCount64,target)=="ArrivalUnobserved","Destination-only duplicate cannot confirm arrival");
        Move(correction);
        var changed = WaypointPositions.Read(player,Kernel.Proxy);
        Check(changed.Sequence>first.Sequence && changed.Position.DistanceTo(correction)<.01,"Real decoder applies subsequent server source correction");
        Check(player.Position.DistanceTo(correction)<.01 && player.Movement.Moving,"Correction rebases native movement from packet source");
        Check(WaypointProgress.CheckVerification(changed,first.Sequence,Environment.TickCount64,target)=="ServerPositionCorrection","Confirmed displacement blocks stale-route completion");
        var now=Environment.TickCount64;var progress=new WaypointProgress(source,target,first.Sequence,now);
        Check(progress.Observe(now,changed,true,true,false)=="Waiting","Observed source progress is distinct from arrival");
        Check(progress.Observe(now,changed,true,false,false)=="Interrupted","Cancel halts observation without sending any command");
        var packetStop=new Packet(0xB023);packetStop.WriteUInt(player.UniqueId);packetStop.WriteUShort(target.Region);
        packetStop.WriteFloat(target.XOffset);packetStop.WriteFloat(target.ZOffset);packetStop.WriteFloat(target.YOffset);packetStop.WriteShort(0);packetStop.Lock();
        var stop=typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Entity.EntityUpdatePositionResponse",true);
        stop.GetMethod("Invoke").Invoke(Activator.CreateInstance(stop),new object[]{packetStop});
        Check(!player.Movement.Moving && player.Position.DistanceTo(target)<.01,"Real B023 applies stopped position when such a packet exists");
        Check(progress.Observe(Environment.TickCount64,WaypointPositions.Read(player,Kernel.Proxy),false,true,false)=="Arrived","Actual fresh stopped position can establish arrival; fixture does not imply packet is mandatory");
        Console.WriteLine($"MOVEMENT_PROTOCOL_PASS checks={_checks}; actual decoders, synthetic packets; no live send"); return 0;
    }
    private static int _checks;
    private static void Check(bool ok, string name) { if (!ok) throw new Exception(name); _checks++; Console.WriteLine("PASS " + name); }
    public static int Run(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Kernel.OfflineMode = true;
        var source = new Position(1000, 1000); var target = new Position(1020, 1000);
        var command = $"move {target.XOffset} {target.YOffset} 0 {target.Region.X} {target.Region.Y}";
        Check(WalkRoutePlan.TryValidate(new[] { "# synthetic", "", command, command }, source, out var points, out _) && points.Count == 2, "Ordered route and duplicate points retained");
        Check(!WalkRoutePlan.TryValidate(null, source, out _, out _), "Missing script refused");
        Check(!WalkRoutePlan.TryValidate(new[] { "// empty" }, source, out _, out _), "Empty route refused");
        Check(!WalkRoutePlan.TryValidate(new[] { command, "unknown 1" }, source, out _, out _), "Unsupported later command fails entire preflight");
        Check(!WalkRoutePlan.TryValidate(new[] { "move NaN 100 0 140 97" }, source, out _, out _), "Nonfinite coordinates refused");
        Check(!WalkRoutePlan.TryValidate(new[] { "move 1 2 3 999 1" }, source, out _, out _), "Invalid sector refused");
        Check(!WalkRoutePlan.TryValidate(new[] { "move 1 2" }, source, out _, out _), "Partial coordinates refused");
        Check(!WalkRoutePlan.TryValidate(new[] { command }, new Position(2000, 1000), out _, out _), "Wrong starting location refused before movement");
        Check(!WalkRoutePlan.TryValidate(new[] { command, "move 1000 1000 0 150 97" }, source, out _, out _), "Unreachable waypoint gap refused before first move");
        WaypointProgress Progress(long timeout = 60000) => new(source, target, 5, 100, timeout);
        WaypointPositions.Sample Sample(Position p, long seq = 6, long tick = 200) => new(seq, tick, p, null);
        var verify = Progress();
        Check(!verify.TryBeginVerification(false,true,true),"No verification move before bounded engine arrival candidate");
        Check(!verify.TryBeginVerification(true,false,true),"Stop blocks native verification");
        Check(!verify.TryBeginVerification(true,true,false),"Unknown initial command blocks verification");
        Check(verify.TryBeginVerification(true,true,true)&&!verify.TryBeginVerification(true,true,true),"Exactly one verification per acknowledged waypoint");
        Check(WaypointProgress.CheckVerification(null,5,300,target)=="ArrivalUnobserved","No final update never fabricated as arrival");
        Check(WaypointProgress.CheckVerification(Sample(target),5,300,target)=="ArrivalObserved","Native verification source near goal proves observed arrival without final packet");
        Check(WaypointProgress.CheckVerification(Sample(source),5,300,target)=="ServerPositionCorrection","No actual movement detected despite estimated completion");
        Check(WaypointProgress.CheckVerification(Sample(target,5),5,300,target)=="ArrivalUnobserved","Previous fix cannot satisfy verification");
        Check(WaypointProgress.CheckVerification(Sample(target),5,4000,target)=="ArrivalUnobserved","Delayed stale source blocks verification");
        Check(Progress().Observe(300, null, false, true, false) == "Waiting", "Local movement timer finishing is NOT arrival proof");
        Check(Progress().Observe(300, Sample(target, 5), false, true, false) == "Waiting", "Old server position cannot prove new waypoint");
        Check(Progress().Observe(300, Sample(target), true, true, false) == "Waiting", "Position at target while moving cannot complete step");
        Check(Progress().Observe(300, Sample(target), false, true, false) == "Arrived", "Fresh server position and stopped movement prove step");
        Check(Progress().Observe(300, Sample(target, 6, 400), false, true, false) == "Waiting", "Future timestamp cannot prove arrival");
        Check(Progress().Observe(4000, Sample(target), false, true, false) == "Waiting", "Stale server fix cannot prove arrival");
        var ordered = Progress();
        Check(ordered.Observe(300, Sample(source, 8), false, true, false) == "Waiting"
            && ordered.Observe(301, Sample(target, 7), false, true, false) == "Waiting", "Older sequence cannot overwrite divergent latest source");
        Check(Progress().Observe(300, Sample(source), false, true, false) == "Waiting", "Acknowledged movement without actual progress cannot advance waypoint");
        Check(Progress().ObserveEngine(300,target,false,true,false,false)=="MoveNotAcknowledged","Engine arrival requires server movement acceptance");
        Check(Progress().ObserveEngine(300,target,true,true,false,true)=="Waiting","Engine arrival refuses moving state");
        Check(Progress().ObserveEngine(300,target,false,true,false,true)=="ArrivedByEngine","Native engine arrival explicitly differs from direct server evidence");
        var borderBefore=new Position(-8390,-2112.5f); var borderAfter=new Position(-8390,-2111.5f);
        Check(borderBefore.Region.Id!=borderAfter.Region.Id,"Recorded one-metre portal crosses a real sector boundary");
        var borderProgress=new WaypointProgress(borderBefore,borderAfter,5,100);
        Check(borderProgress.ObserveEngine(300,borderBefore,false,true,false,true)=="Waiting","Acceptance on old side cannot complete a one-metre portal");
        Check(borderProgress.Observe(300,Sample(borderBefore),false,true,false)=="Waiting","Fresh source sample on wrong side cannot prove border arrival");
        Check(borderProgress.ObserveEngine(400,borderAfter,false,true,false,true)=="ArrivedByEngine","Border arrival requires target region engine state");
        var crossing=new FunSro.Core.Objects.Spawn.SpawnedEntity { Movement=new Movement { Source=borderBefore } };
        crossing.State.RunSpeed=100; crossing.State.WalkSpeed=100;
        crossing.Move(borderAfter);
        Check(crossing.Movement.Moving&&crossing.Movement.HasDestination,"One-metre cross-region movement must retain native engine progression");
        crossing.Update(1000);
        Check(!crossing.Movement.Moving&&crossing.Position.Region.Id==borderAfter.Region.Id,"Native tick completes the short border transition");
        crossing.Move(borderBefore); crossing.Update(1000);
        Check(!crossing.Movement.Moving&&crossing.Position.Region.Id==borderBefore.Region.Id,"Reverse-direction short border movement also completes");
        crossing.Move(new Position(borderBefore.X+.5f,borderBefore.Y));
        Check(!crossing.Movement.Moving,"Same-region short-move suppression is preserved");
        crossing.State.RunSpeed=0; crossing.State.WalkSpeed=0; crossing.Move(borderAfter);
        Check(!crossing.Movement.Moving,"Zero speed cannot create an invalid cross-border movement duration");
        Check(Progress().ObserveEngine(300,target,false,false,false,true)=="Interrupted","Engine mode respects Stop/session loss");
        Check(Progress().ObserveEngine(300,target,false,true,true,true)=="MovementRedirected","Engine mode rejects redirection");
        Check(Progress().ObserveEngine(15100,source,false,true,false,true)=="StuckOrMissingEngineProgress","Engine mode has bounded stuck detection");
        Check(Progress().Observe(5000, Sample(target), false, true, false) == "Waiting", "Stale position refused");
        Check(Progress().Observe(300, Sample(target), false, false, false) == "Interrupted", "Stop disconnect and session replacement block arrival");
        Check(Progress().Observe(300, Sample(target), false, true, true) == "MovementRedirected", "Unexpected movement target interrupts route");
        Check(Progress().Observe(300, Sample(new Position(2000, 1000)), false, true, false) == "UnexpectedPosition", "Teleport or large position jump interrupts route");
        Check(Progress(1000).Observe(1200, null, false, true, false) == "WaypointTimeout", "Bounded waypoint deadline");
        Check(Progress().Observe(15100, null, false, true, false) == "StuckOrMissingServerProgress", "Stuck or missing server evidence halts without retry");
        var advancing = Progress(); advancing.Observe(14000, Sample(new Position(1010, 1000), 6, 14000), true, true, false);
        Check(advancing.Observe(20000, null, true, true, false) == "Waiting", "Real server progress renews stuck window");
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 123 }; var session = new object();
        WaypointPositions.Record(player, source, session);
        Check(WaypointPositions.Read(player, new object()) == null && WaypointPositions.Read(new Player(0), session) == null, "Evidence cannot cross proxy or player identity");
        typeof(Game).GetProperty("Player").SetValue(null, player);
        // Exercise the actual existing packet decoder, not just the observer's Record method.
        var packet = new Packet(0xB023); packet.WriteUInt(player.UniqueId); packet.WriteUShort(target.Region);
        packet.WriteFloat(target.XOffset); packet.WriteFloat(target.ZOffset); packet.WriteFloat(target.YOffset); packet.WriteShort(0); packet.Lock();
        var handlerType = typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Entity.EntityUpdatePositionResponse", true);
        handlerType.GetMethod("Invoke").Invoke(Activator.CreateInstance(handlerType), new object[] { packet });
        Check(WaypointPositions.Read(player, Kernel.Proxy)?.Position.DistanceTo(target) < .1 && !player.Movement.Moving, "Actual B023 decoder records authoritative stopped position Offline");
        var sourceSample=WaypointPositions.Read(player,Kernel.Proxy);
        var acceptedPacket=new Packet(0xB021);acceptedPacket.WriteUInt(player.UniqueId);acceptedPacket.WriteBool(true);
        acceptedPacket.WriteUShort(target.Region);acceptedPacket.WriteShort(target.XOffset);acceptedPacket.WriteShort(target.ZOffset);acceptedPacket.WriteShort(target.YOffset);acceptedPacket.WriteBool(false);acceptedPacket.Lock();
        var moveHandler=typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Entity.EntityUpdateMovementResponse",true);
        moveHandler.GetMethod("Invoke").Invoke(Activator.CreateInstance(moveHandler),new object[]{acceptedPacket});
        Check(WaypointPositions.ReadDestination(player,Kernel.Proxy)?.Position.DistanceTo(target)<.1,"Actual B021 decoder correlates accepted destination");
        Check(ReferenceEquals(sourceSample,WaypointPositions.Read(player,Kernel.Proxy)),"Destination acceptance never fabricated as actual source position");
        typeof(Game).GetProperty("Ready").SetValue(null, true); Kernel.Bot = new Bot(); ScriptManager.Initialize();
        var fake = new MoveFixture(); ScriptManager.CommandHandlers.Clear(); ScriptManager.CommandHandlers.Add(fake);
        ScriptManager.Load(new[] { command, "bad" }); ScriptManager.RunScript(false, true, true);
        Check(fake.Calls == 0 && !ScriptManager.LastRunSucceeded && !ScriptManager.Running, "Actual strict loader preflights all lines before first command");
        ScriptManager.Load(new[] { command }); var task = Task.Run(() => ScriptManager.RunScript(false, true, true));
        Check(fake.Entered.Wait(3000), "Actual script execution enters one handler");
        ScriptManager.RunScript(false, true, true); Check(fake.Calls == 1, "Concurrent script cannot send duplicate waypoint");
        ScriptManager.Stop(); fake.Release.Set(); Check(task.Wait(3000), "Stop unblocks route worker");
        Check(!ScriptManager.LastRunSucceeded && !ScriptManager.Running && !ScriptManager.RequireConfirmedWaypoints, "Cancelled route never reports success and releases strict mode");
        Check(typeof(ScriptManager).GetMethod("RunScript", new[] { typeof(bool), typeof(bool) }) != null, "Original two-argument plugin ABI retained");
        var completed = new MoveFixture(); completed.Release.Set(); ScriptManager.CommandHandlers.Clear(); ScriptManager.CommandHandlers.Add(completed);
        ScriptManager.Load(new[] { command, command }); ScriptManager.RunScript(false, true, true);
        Check(completed.Calls == 2 && ScriptManager.LastRunSucceeded && !ScriptManager.Running, "Successful synthetic route executes all waypoints in order and releases lease");
        ScriptManager.Load(new[] { command }); ScriptManager.RunScript(false, true);
        Check(completed.Calls == 3 && ScriptManager.LastRunSucceeded && !ScriptManager.RequireConfirmedWaypoints, "Legacy town script execution retains its original mode");
        typeof(Game).GetProperty("Ready").SetValue(null, false);
        if (args.Length > 0) Ui(args);
        Console.WriteLine("WALK_PASS checks=" + _checks + "; synthetic Offline only; NO movement or live arrival proved"); return 0;
    }
    private sealed class MoveFixture : IScriptCommand
    {
        public string Name => "move"; public bool IsBusy => false;
        public Dictionary<string,string> Arguments => new();
        public int Calls; public ManualResetEventSlim Entered = new(), Release = new();
        public bool Execute(string[] args) { Interlocked.Increment(ref Calls); Entered.Set(); Release.Wait(3000); return true; }
        public void Stop() { }
    }
    private sealed class MountFixture : FunSro.Core.Objects.Cos.Cos
    {
        public int Calls;public System.Action OnDismount;
        public override bool Dismount(){Calls++;OnDismount?.Invoke();return true;}
    }
    private static void Ui(string[] args)
    {
        Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("SyntheticWalk"); ProfileManager.SetSelectedProfile("SyntheticWalk"); GlobalConfig.Load();
        var assembly = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "FunSro.Training.dll"));
        var prepare=assembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationExecutor",true).GetMethod("PrepareFootTravel",BindingFlags.NonPublic|BindingFlags.Static);
        var actor=Game.Player;actor.Movement.Moving=false;
        bool Prep(Func<bool> current){object[] call={actor,current,null,20};return (bool)prepare.Invoke(null,call);}
        actor.Vehicle=null;Check(Prep(()=>true),"Strict preparation accepts unmounted stationary actor without commands");
        var mountFixture=new MountFixture{UniqueId=77};actor.Vehicle=mountFixture;mountFixture.OnDismount=()=>actor.Vehicle=null;
        Check(Prep(()=>true)&&mountFixture.Calls==1&&!actor.HasActiveVehicle,"Native-confirmed dismount permits strict walking without changing mount preference");
        mountFixture=new MountFixture{UniqueId=78};actor.Vehicle=mountFixture;
        Check(!Prep(()=>true)&&mountFixture.Calls==1&&actor.HasActiveVehicle,"Unconfirmed dismount times out once without falsifying vehicle state");
        mountFixture=new MountFixture{UniqueId=79};actor.Vehicle=mountFixture;
        Check(!Prep(()=>false)&&mountFixture.Calls==0,"Stop prevents dismount submission");
        actor.Movement.Moving=true;
        Check(!Prep(()=>true)&&mountFixture.Calls==0&&actor.Movement.Moving,"Existing movement remains untouched and blocks conflicting dismount");
        actor.Movement.Moving=false;bool currentSession=true;mountFixture.OnDismount=()=>{actor.Vehicle=null;currentSession=false;};
        Check(!Prep(()=>currentSession)&&mountFixture.Calls==1,"Session loss during dismount cannot start walking");
        actor.Vehicle=null;
        var viewType = assembly.GetType("FunSro.Training.Views.Main", true);
        using var view = (Control)Activator.CreateInstance(viewType);
        var load = viewType.GetMethod("LoadSettings", BindingFlags.Instance | BindingFlags.NonPublic);
        var loaded = viewType.GetField("_settingsLoaded", BindingFlags.Instance | BindingFlags.NonPublic);
        var reverse = view.Controls.Find("checkBoxUseReverse", true).Single();
        var auto = view.Controls.Find("checkAutoRoute", true).Single();
        bool Checked(Control c) => (bool)c.GetType().GetProperty("Checked").GetValue(c);
        void Set(Control c, bool value) => c.GetType().GetProperty("Checked").SetValue(c, value);
        PlayerConfig.Load("SyntheticWalkA"); PlayerConfig.Set("FunSro.Training.checkBoxUseReverse", false);
        PlayerConfig.Set("FunSro.Training.checkUseMount", false); PlayerConfig.Set("FunSro.Training.checkUseSpeedDrug", false);
        loaded.SetValue(view, false); load.Invoke(view, null); loaded.SetValue(view, true);
        var mount = view.Controls.Find("checkUseMount", true).Single();
        Check(!Checked(reverse) && !Checked(mount), "Nested Walk settings actually load saved false values");
        Set(reverse,true); Check(PlayerConfig.Get<bool>("FunSro.Training.checkBoxUseReverse"), "Reverse checkbox saves original compatible setting");
        Set(reverse,false); Check(!PlayerConfig.Get<bool>("FunSro.Training.checkBoxUseReverse"), "Walk-only selection persists Reverse disabled");
        Set(reverse,true); Set(auto,true);
        Check(Checked(reverse) && Checked(auto), "Reverse and automatic fallback remain independently enabled");
        Set(reverse,false);
        Check(Checked(auto), "Disabling Reverse preserves Automatic route");
        PlayerConfig.Save(); PlayerConfig.Load("SyntheticWalkB"); PlayerConfig.Set("FunSro.Training.checkBoxUseReverse", true);
        loaded.SetValue(view, false); load.Invoke(view, null); loaded.SetValue(view, true);
        Check(Checked(reverse), "Profile B independently loads Reverse");
        PlayerConfig.Load("SyntheticWalkA"); loaded.SetValue(view, false); load.Invoke(view, null); loaded.SetValue(view, true);
        Check(!Checked(reverse) && Checked(auto) && !PlayerConfig.Get<bool>("FunSro.Training.checkUseSpeedDrug"), "A reload preserves independent options and consumable preferences");
        var loopType = assembly.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        var bundles = assembly.GetType("FunSro.Training.Bundle.Bundles", true);
        var loop = bundles.GetProperty("Loop").GetValue(null);
        var savedPlayer=Game.Player;typeof(Game).GetProperty("Player").SetValue(null,null);Kernel.Bot.Running=false;
        typeof(Game).GetProperty("Ready").SetValue(null,true);
        try {loopType.GetMethod("Start").Invoke(loop,null);Check(!(bool)loopType.GetProperty("Running").GetValue(loop),"Stopped Training cannot re-enter town services or dereference transitioning player");}
        finally {typeof(Game).GetProperty("Player").SetValue(null,savedPlayer);typeof(Game).GetProperty("Ready").SetValue(null,false);}
        loopType.GetField("_returnBlocked", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(loop, true);
        Kernel.Bot.Running = true; Game.Player.State.LifeState = LifeState.Alive;
        typeof(Game).GetProperty("Ready").SetValue(null, true);
        var bootstrap = Activator.CreateInstance(assembly.GetType("FunSro.Training.Bootstrap", true));
        bootstrap.GetType().GetMethod("Tick").Invoke(bootstrap, null);
        Check((bool)loopType.GetProperty("SuppressTraining").GetValue(loop), "Actual Training tick cannot clear failed walk using legacy 80m proximity band");
        Kernel.Bot.Running = false; loopType.GetMethod("Stop").Invoke(loop, null);
        typeof(Game).GetProperty("Ready").SetValue(null, false);
        Check(!(bool)loopType.GetProperty("SuppressTraining").GetValue(loop), "Actual Loop Stop clears failed-walk suppression");
        var shortSource=new Position(1000,1000);var shortGoal=new Position(1020,1000);
        Game.Player.Movement=new Movement { Source=shortSource };
        PlayerConfig.Set("FunSro.Area.Region",shortGoal.Region.Id);PlayerConfig.Set("FunSro.Area.X",shortGoal.XOffset);PlayerConfig.Set("FunSro.Area.Y",shortGoal.YOffset);PlayerConfig.Set("FunSro.Area.Z",0);PlayerConfig.Set("FunSro.Area.Radius",5);
        PlayerConfig.Set("FunSro.Training.checkAutoRoute",false);PlayerConfig.Set("FunSro.Training.checkBoxUseReverse",false);
        PlayerConfig.Set("FunSro.Walkback.File",Path.Combine(Kernel.UserPath,"missing-selected-short-route.rbs"));
        var trainingBot=Activator.CreateInstance(assembly.GetType("FunSro.Training.Bot.Botbase",true));
        trainingBot.GetType().GetMethod("Reload").Invoke(trainingBot,null);
        assembly.GetType("FunSro.Training.Container",true).GetProperty("Bot").SetValue(null,trainingBot);
        Kernel.Bot.Running=true;typeof(Game).GetProperty("Ready").SetValue(null,true);
        bootstrap.GetType().GetMethod("Tick").Invoke(bootstrap,null);
        Check((bool)loopType.GetProperty("SuppressTraining").GetValue(loop),"Selected short walkscript cannot be bypassed by ordinary training within 80m");
        Check(!Kernel.Bot.Running,"Terminal route failure updates actual running state instead of appearing started");
        Kernel.Bot.Running=false;loopType.GetMethod("Stop").Invoke(loop,null);typeof(Game).GetProperty("Ready").SetValue(null,false);
        using var host = new Form { Text = "FunSRO Walk mode - OFFLINE SYNTHETIC", Width = 1000, Height = 660 };
        host.Controls.Add(view); view.Dock = DockStyle.Fill; host.Show();
        if (args.Length > 2 && int.TryParse(args[2], out var hold))
        { var end = Environment.TickCount64 + Math.Clamp(hold, 0, 60) * 1000; while(Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(30); } }
        host.Hide();
    }
}




