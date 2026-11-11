using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;

namespace InstanceProbe;
internal static class ReverseFallbackProbe
{
    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("SyntheticReverse"); ProfileManager.SetSelectedProfile("SyntheticReverse"); GlobalConfig.Load();
        Game.ReferenceManager = new ReferenceManager(); Kernel.Bot = new Bot();
        var assembly = Assembly.LoadFrom(Path.Combine(args[0], "FunSro.Training.dll"));
        var policy = assembly.GetType("FunSro.Training.Bundle.Loop.ReverseReturnPolicy", true);
        int checks = 0;
        void Check(bool pass, string name) { if (!pass) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
        if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "DailyLocalRoutesOnly.flag")))
        {
            var local = assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
            Check((bool)local.GetField("DailyLocalRoutesOnly", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null), "Daily package enables local-only policy");
            object[] routeArgs = { new Position(1000,1000), new Position(3000,1000), null, null };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Check(!(bool)local.GetMethod("TryBuild").Invoke(null,routeArgs) && routeArgs[2]==null && ((string)routeArgs[3]).Contains("1000m"), "Unsupported Daily trip fails before NavMesh load or any movement");
            var world = assembly.GetType("FunSro.Training.Bundle.Loop.WorldNavigationPlanner", true);
            object[] planArgs = { new Position(1000,1000), new Position(1010,1000), true, 10000, null, null };
            Check(!(bool)world.GetMethod("TryPlan",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,planArgs) && planArgs[4]==null && ((string)planArgs[5]).Contains("Daily release"), "Daily global fallback denied even with NPC option enabled");
            Check(watch.ElapsedMilliseconds<1000, "Unavailable Daily route returns promptly without hanging loop");
        }
        string Choose(bool reverse, bool auto, bool manual = false, bool pending = false, bool attempted = false) =>
            policy.GetMethod("Choose").Invoke(null, new object[] { reverse, auto, manual, pending, attempted }).ToString();
        Check(Choose(true,true)=="Reverse", "Both ON prioritizes Reverse");
        Check(Choose(false,true)=="AutomaticWalk", "Walk-only never chooses Reverse");
        Check(Choose(true,false,attempted:true)=="Blocked", "Reverse-only unavailable cannot authorize walking");
        Check(Choose(false,false)=="Blocked" && Choose(false,false,true)=="ManualWalk", "Both OFF requires an explicit manual script");
        Check(Choose(true,true,attempted:true)=="AutomaticWalk", "Confirmed unavailable/rejected Reverse permits enabled automatic fallback");
        Check(Choose(true,false,true,attempted:true)=="ManualWalk", "Explicit manual fallback remains compatible");
        Check(Choose(false,true,pending:true)=="Waiting", "Disabling Reverse does not authorize walking over an unresolved use");
        Packet Request(object owner, byte slot = 17)
        { var p = new Packet(0x704C); p.WriteByte(slot); p.Lock(); ItemUseEvidence.Request(owner,p); return p; }
        void Respond(object owner, byte status, byte slot = 17)
        { var p = new Packet(0xB04C); p.WriteByte(status); if(status==1){p.WriteByte(slot);p.WriteUShort(0);} p.Lock(); ItemUseEvidence.Response(owner,p); }
        object Begin(ItemUseEvidence.Attempt attempt, object owner)
        {var p=Activator.CreateInstance(policy); policy.GetMethod("Begin").Invoke(p,new object[]{attempt,owner,0L,0L});return p;}
        string Observe(object p, object owner, long time, long serial=0, bool consumed=false, bool unchanged=true, bool area=true, bool ready=true, bool teleporting=false) =>
            policy.GetMethod("Observe").Invoke(p,new object[]{owner,time,serial,ready,teleporting,consumed,unchanged,area}).ToString();
        var owner=new object();var packet=Request(owner);var attempt=ItemUseEvidence.For(packet);var gate=Begin(attempt,owner);
        Check(Observe(gate,owner,20001)=="Unknown" && (bool)policy.GetProperty("Pending").GetValue(gate), "Unknown timeout retains pending use and cannot walk");
        Respond(owner,1);
        Check(attempt.Outcome==ItemUseOutcome.Acknowledged && Observe(gate,owner,21000)=="Unknown", "Late ACK alone is not actual transfer");
        Check(Observe(gate,owner,22000,1,true,false)=="Arrived", "Late ACK plus actual transfer and one-item delta resolves arrival");
        owner=new object();packet=Request(owner);attempt=ItemUseEvidence.For(packet);gate=Begin(attempt,owner);Respond(owner,2);
        Check(attempt.Outcome==ItemUseOutcome.Rejected && Observe(gate,owner,500)=="Unavailable", "Correlated server rejection permits explicit fallback");
        owner=new object();packet=Request(owner);attempt=ItemUseEvidence.For(packet);gate=Begin(attempt,owner);
        Check(Observe(gate,owner,21000,0,true,false)=="Unknown", "Consumption without transfer cannot authorize walking");
        Check(Observe(gate,owner,22000,1,true,false)=="Arrived", "Actual transfer and consumption can resolve missing ACK");
        Check(!ItemUseEvidence.HasPending(owner) && ItemUseEvidence.For(packet).Outcome==ItemUseOutcome.CompletedByState,
            "Native transfer and exact consumption release only the correlated item fence without fabricating ACK");
        owner=new object();packet=Request(owner);Respond(owner,1,18);
        Check(ItemUseEvidence.For(packet).Outcome==ItemUseOutcome.Unknown && ItemUseEvidence.HasPending(owner), "Wrong-slot ACK cannot confirm Reverse");
        owner=new object();packet=Request(owner);Request(owner,24);Respond(owner,2);
        Check(ItemUseEvidence.For(packet).Outcome==ItemUseOutcome.Unknown && ItemUseEvidence.HasPending(owner), "Ambiguous concurrent-use rejection cannot be attributed to Reverse");
        owner=new object();packet=Request(owner);ItemUseEvidence.Request(owner,packet);Respond(owner,1);
        Check(ItemUseEvidence.For(packet).Outcome==ItemUseOutcome.Acknowledged && !ItemUseEvidence.HasPending(owner), "Duplicate request observation does not create duplicate consumption");
        Respond(owner,1); Check(!ItemUseEvidence.HasPending(owner), "Duplicate response is idempotent");
        var untouched=new Packet(0x704C);untouched.WriteByte(24);untouched.WriteUInt(123);untouched.Lock();var bytes=untouched.GetBytes().ToArray();ItemUseEvidence.Request(new object(),untouched);
        Check(bytes.SequenceEqual(untouched.GetBytes()),"Correlation tracking never changes native packet bytes");
        var otherOpcode=new Packet(0x7034);otherOpcode.WriteByte(1);otherOpcode.Lock();ItemUseEvidence.Request(new object(),otherOpcode);
        Check(ItemUseEvidence.For(otherOpcode)==null,"Inventory Sort and other opcodes are outside item-use tracking");
        owner=new object();packet=Request(owner);gate=Begin(ItemUseEvidence.For(packet),owner);
        Check(Observe(gate,new object(),100,ready:false)=="Waiting", "New disconnected session cannot claim fresh position");
        Check(Observe(gate,new object(),200,ready:true)=="NewSession", "Fresh ready connection discards stale transaction ownership");
        owner=new object();packet=Request(owner);gate=Begin(ItemUseEvidence.For(packet),owner);
        bool duplicate=false;try{policy.GetMethod("Begin").Invoke(gate,new object[]{ItemUseEvidence.For(packet),owner,1L,0L});}catch(TargetInvocationException e)when(e.InnerException is InvalidOperationException){duplicate=true;}
        Check(duplicate, "Second Reverse cannot begin while outcome is unresolved");
        Check(new InventoryItem { Slot=17 }.UseToObserved(1).Outcome==ItemUseOutcome.NotSent, "Offline observed-use cannot send item packet");
        Check(!PacketManager.SendObservedItemUse(new Packet(0x704C),null,null,null,null), "Unavailable connection cannot submit observed item use");
        bool general=false;try{PacketManager.SendObservedItemUse(new Packet(0x6103),null,null,null,null);}catch(ArgumentException){general=true;}
        Check(general,"Observed-use sender rejects unrelated opcodes");
        var loopType=assembly.GetType("FunSro.Training.Bundle.Loop.LoopBundle",true);var loop=Activator.CreateInstance(loopType);
        var waitingField=loopType.GetField("_waitingForOtherItemUse",BindingFlags.Instance|BindingFlags.NonPublic);
        var blockedField=loopType.GetField("_returnBlocked",BindingFlags.Instance|BindingFlags.NonPublic);
        var waitMethod=loopType.GetMethod("WaitForOtherItemUse",BindingFlags.Instance|BindingFlags.NonPublic);
        var proxyFixture=new Proxy();var serverFixture=new Server();
        typeof(Proxy).GetProperty("Server").SetValue(proxyFixture,serverFixture);Kernel.Proxy=proxyFixture;
        var otherRequest=Request(serverFixture,33);
        Check((bool)waitMethod.Invoke(loop,null) && (bool)waitingField.GetValue(loop) && !(bool)blockedField.GetValue(loop),
            "Other item Pending suppresses return without permanent navigation-failure latch");
        Check(ItemUseEvidence.DescribePending(serverFixture).Contains("slot=33"),"Pending diagnostic identifies source slot without account data");
        Respond(serverFixture,1,33);
        Check(!(bool)waitMethod.Invoke(loop,null) && !(bool)waitingField.GetValue(loop),
            "Late confirmed other item automatically releases return wait and reevaluates policy");
        otherRequest=Request(serverFixture,34);waitMethod.Invoke(loop,null);Respond(serverFixture,2);
        Check(!(bool)waitMethod.Invoke(loop,null),"Rejected other item also permits fresh return preflight, not duplicate Reverse");
        otherRequest=Request(serverFixture,35);waitMethod.Invoke(loop,null);
        loopType.GetMethod("Stop").Invoke(loop,null);
        Check(!(bool)waitingField.GetValue(loop) && ItemUseEvidence.HasPending(serverFixture),
            "Stop clears workflow wait but preserves unresolved item evidence and sends no movement");
        Check((bool)waitMethod.Invoke(loop,null),"Restart cannot bypass an item whose server outcome is still unknown");
        var overlappingOwner=new object();var first=Request(overlappingOwner,40);Request(overlappingOwner,41);
        Check(!ItemUseEvidence.ConfirmTransferredUse(overlappingOwner,ItemUseEvidence.For(first))&&ItemUseEvidence.HasPending(overlappingOwner),
            "Transfer proof cannot clear another outstanding or ambiguous item use");
        Kernel.Proxy=null;
        var realGate=loopType.GetField("_reverseProgress",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(loop);
        owner=new object();packet=Request(owner);policy.GetMethod("Begin").Invoke(realGate,new object[]{ItemUseEvidence.For(packet),owner,0L,0L});
        loopType.GetMethod("Stop").Invoke(loop,null);
        Check((bool)policy.GetProperty("Pending").GetValue(realGate), "Actual Loop Stop preserves unresolved Reverse instead of allowing duplicate use");
        var viewType=assembly.GetType("FunSro.Training.Views.Main",true);using var view=(Control)Activator.CreateInstance(viewType);
        using var host=new Form{Text="FunSRO Reverse / SmartRoute — OFFLINE",Width=1000,Height=680};host.Controls.Add(view);view.Dock=DockStyle.Fill;host.Show();
        var reverse=view.Controls.Find("checkBoxUseReverse",true).Single();var auto=view.Controls.Find("checkAutoRoute",true).Single();
        var destination=(ComboBox)view.Controls.Find("comboReverseDestination",true).Single();
        var load=viewType.GetMethod("OnLoadCharacter",BindingFlags.Instance|BindingFlags.NonPublic);
        void Set(Control c,bool value)=>c.GetType().GetProperty("Checked").SetValue(c,value);
        bool Checked(Control c)=>(bool)c.GetType().GetProperty("Checked").GetValue(c);
        PlayerConfig.Load("LegacyBeta1");PlayerConfig.Set("FunSro.Training.checkBoxUseReverse",true);PlayerConfig.Set("FunSro.Training.comboReverseDestination",1);load.Invoke(view,null);
        Check(reverse.Visible && Checked(reverse) && !Checked(auto) && destination.SelectedIndex==1,"Legacy Reverse key and Last recall load without schema conversion");
        Check(view.Controls.Find("comboReturnMode",true).Length==0,"Replacement return-mode dropdown is removed");
        Set(auto,true);Check(Checked(reverse)&&Checked(auto),"UI allows both options without auto-disable");PlayerConfig.Save();
        var configLoop=Activator.CreateInstance(loopType);loopType.GetMethod("Refresh").Invoke(configLoop,null);var config=loopType.GetProperty("Config").GetValue(configLoop);
        Check((bool)config.GetType().GetProperty("UseReverse").GetValue(config)&&(bool)config.GetType().GetProperty("UseAutoRoute").GetValue(config),"Actual Loop Refresh no longer masks Reverse when AutoRoute ON");
        PlayerConfig.Load("LegacyBeta2");PlayerConfig.Set("FunSro.Training.checkBoxUseReverse",false);PlayerConfig.Set("FunSro.Training.checkAutoRoute",true);PlayerConfig.Set("FunSro.Training.comboReverseDestination",0);load.Invoke(view,null);PlayerConfig.Save();
        Check(!Checked(reverse)&&Checked(auto)&&destination.SelectedIndex==0,"Other character independently preserves Walk-only and Last death");
        PlayerConfig.Load("LegacyBeta1");load.Invoke(view,null);
        Check(Checked(reverse)&&Checked(auto)&&destination.SelectedIndex==1,"Restart-style reload retains both options and original destination");
        Set(auto,false);Check(Checked(reverse),"Disabling AutoRoute cannot clear Reverse");Set(auto,true);Set(reverse,false);Check(Checked(auto),"Disabling Reverse cannot clear AutoRoute");
        if(args.Length>2 && int.TryParse(args[2],out var hold)){Set(reverse,true);Set(auto,true);destination.SelectedIndex=1;var end=Environment.TickCount64+Math.Clamp(hold,0,60)*1000;while(Environment.TickCount64<end){Application.DoEvents();System.Threading.Thread.Sleep(30);}}
        Console.WriteLine("REVERSE_FALLBACK_PASS checks="+checks+"; Offline mocked responses; no live scroll or movement");return 0;
    }
}
