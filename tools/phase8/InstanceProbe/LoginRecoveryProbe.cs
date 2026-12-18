using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Components.Scripting;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Plugins;

namespace InstanceProbe;

internal static class LoginRecoveryProbe
{
    public static int RecoverySettings(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("DelayFixture"); ProfileManager.SetSelectedProfile("DelayFixture"); GlobalConfig.Load();
        var general = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "FunSro.General.dll"));
        var method = general.GetType("FunSro.General.Components.LoginRecovery", true).GetMethod("ReadOptions", BindingFlags.Static | BindingFlags.NonPublic);
        LoginRecoveryOptions Read() => (LoginRecoveryOptions)method.Invoke(null, null);
        GlobalConfig.Set("FunSRO.Login.AutoReconnect", true);
        GlobalConfig.Set("FunSRO.Login.KeepReconnecting", true);
        GlobalConfig.Set("FunSRO.Login.RetryDelaySeconds", 20);
        GlobalConfig.Set("FunSro.General.EnableWaitAfterDC", false);
        GlobalConfig.Set("FunSro.General.WaitAfterDC", 3);
        Check(Read().RetryDelaySeconds == 20, "Unchecked WaitAfterDC adds no minutes; explicit safety retry delay remains20");
        GlobalConfig.Set("FunSro.General.EnableWaitAfterDC", true);
        Check(Read().RetryDelaySeconds == 180, "Enabled WaitAfterDC3min takes precedence over saved retry20s");
        GlobalConfig.Set("FunSro.General.EnableLoginDelay", true); GlobalConfig.Set("FunSro.General.LoginDelay", 3);
        Check(Read().RetryDelaySeconds == 180, "LoginDelay does not alter reconnect wait setting");
        Check(!Read().Enabled && Read().KeepReconnecting, "Offline still prevents reconnect even with persistent preference");
        var recoveryType=general.GetType("FunSro.General.Components.LoginRecovery",true);
        recoveryType.GetMethod("Configure",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{null});
        var resumeField=recoveryType.GetField("AutoResumeAllowed",BindingFlags.Static|BindingFlags.NonPublic);
        typeof(Game).GetProperty("Ready").SetValue(null,true);GlobalConfig.Set("FunSro.General.StartBot",true);
        EventManager.FireEvent("OnStartBot");Check((bool)resumeField.GetValue(null),"Explicit Start arms configured recovery resume");
        EventManager.FireEvent("OnStopBot");Check(!(bool)resumeField.GetValue(null),"Stop revokes recovery auto-resume");
        EventManager.FireEvent("OnStartBot");Check((bool)resumeField.GetValue(null),"Start after Stop re-arms configured recovery resume");
        GlobalConfig.Set("FunSro.General.StartBot",false);EventManager.FireEvent("OnStartBot");Check(!(bool)resumeField.GetValue(null),"Disabled AutoStart is not silently enabled");
        typeof(Game).GetProperty("Ready").SetValue(null,false);
        var training = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "FunSro.Training.dll"));
        var policyType = training.GetType("FunSro.Training.BoundedTrainingPolicy", true);
        var policy = Activator.CreateInstance(policyType, new object[] { 0L, false });
        object Stop(long now, int hp) => policyType.GetMethod("StopReason").Invoke(policy, new object[] { now, true, true, hp, 1000 });
        Check(Stop(15001, 100) == null, "Explicit no-target wait trial remains active after15s");
        Check((string)Stop(45000, 100) == "45SecondDeadline", "No-target wait trial retains hard45s cap");
        Check((string)Stop(15001, 69) == "HpBelow70Percent", "No-target wait preserves HP safety stop");
        var recovery=general.GetType("FunSro.General.Components.LoginRecovery",true);
        var actualPolicy=(LoginRecoveryPolicy)recovery.GetField("Policy",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var generation=actualPolicy.Begin(new LoginRecoveryOptions(MaximumAttempts:10),0);
        actualPolicy.Advance(generation,LoginStage.Ready,1);
        var status=(string)recovery.GetProperty("DisplayStatus",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Check(!status.Contains('[')&&!status.Contains("/10"),"Connected Ready status has no recovery attempt counter");
        Check(!actualPolicy.TryClaimRecovery(999999,true,out _),"Healthy Ready session cannot claim restart");
        Console.WriteLine("RECOVERY_SETTINGS_PASS checks=" + _checks); return 0;
    }

    private static int _checks;
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); _checks++; Console.WriteLine("PASS " + label); }
    private static void Ready(bool value) => typeof(Game).GetProperty("Ready").SetValue(null, value);

    public static int Selectors(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("SyntheticSelectors"); ProfileManager.SetSelectedProfile("SyntheticSelectors"); GlobalConfig.Load(); Kernel.Bot = new Bot();
        var assembly = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "Data", "Plugins", "FunSro.General.dll"));
        var accountType = assembly.GetType("FunSro.General.Models.Account", true);
        var accountsType = assembly.GetType("FunSro.General.Components.Accounts", true);
        var account = Activator.CreateInstance(accountType, true);
        accountType.GetProperty("Username").SetValue(account, "SyntheticAccount");
        accountType.GetProperty("SelectedCharacter").SetValue(account, "SyntheticCharacter");
        accountType.GetProperty("Characters").SetValue(account, new List<string> { "SyntheticCharacter" });
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(accountType)); list.Add(account);
        accountsType.GetProperty("SavedAccounts").SetValue(null, list);
        GlobalConfig.Set("FunSro.General.AutoLoginAccountUsername", "SyntheticAccount");
        using var view = (Control)Activator.CreateInstance(assembly.GetType("FunSro.General.Views.Main", true), true);
        using var host = new Form { Text = "FunSRO Offline Login Selector Validation", ClientSize = new System.Drawing.Size(900, 650) };
        host.Controls.Add(view); view.Dock = DockStyle.Fill; host.Show(); host.Update();
        var load = view.GetType().GetMethod("LoadAccounts", BindingFlags.NonPublic | BindingFlags.Instance);
        bool defect = false;
        try
        {
            load.Invoke(view, null); load.Invoke(view, null);
            var selector = (ComboBox)view.Controls.Find("comboAccounts", true).Single();
            selector.SelectedIndex = -1; // A legal WinForms transient selection, independent of Clear's event behavior.
            load.Invoke(view, null);
        }
        catch (Exception ex)
        {
            var error = ex is TargetInvocationException ? ex.InnerException : ex;
            defect = error is NullReferenceException; Console.WriteLine("SELECTOR_REPRO " + error?.GetType().Name); Console.WriteLine(error?.StackTrace);
        }
        bool expectDefect = args.Length > 2 && args[2] == "expect-defect";
        Check(defect == expectDefect, expectDefect ? "Actual beta.2 empty-selection event reproduces null selection defect" : "Repeated refresh and empty-selection event succeed");
        if (!defect)
        {
            Check(GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername") == "SyntheticAccount", "Selected account preserved across refresh");
            Check((string)accountType.GetProperty("SelectedCharacter").GetValue(account) == "SyntheticCharacter", "Selected character preserved across refresh");
        }
        Console.WriteLine("LOGIN_SELECTORS_PASS checks=" + _checks + "; synthetic account only; no connection"); return 0;
    }

    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[0]); Directory.CreateDirectory(Kernel.UserPath);
        var policy = new LoginRecoveryPolicy(); var settings = new LoginRecoveryOptions(true);
        var previousProxy=Kernel.Proxy;
        try
        {
            var replacement=(Proxy)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Proxy));
            typeof(Proxy).GetProperty("Client").SetValue(replacement,new FunSro.Core.Network.Client());
            typeof(Proxy).GetProperty("Server").SetValue(replacement,new Server());
            Kernel.Proxy=replacement;
            var staleClient=new FunSro.Core.Network.Client {EnablePacketDispatcher=true};
            typeof(FunSro.Core.Network.Client).GetMethod("OnBeginReceiveCallback",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(staleClient,new object[]{null});
            Check(ReferenceEquals(Kernel.Proxy,replacement),"Stale client callback cannot touch replacement proxy or socket");
            var staleServer=new Server {EnablePacketDispatcher=true};
            typeof(Server).GetMethod("OnBeginReceiveCallback",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(staleServer,new object[]{null});
            Check(ReferenceEquals(Kernel.Proxy,replacement),"Stale server callback cannot restart replacement session");
        }
        finally {Kernel.Proxy=previousProxy;}
        var resetPolicy=new LoginRecoveryPolicy();
        foreach(var resetFailure in new[]{LoginFailure.InitializationTimeout,LoginFailure.ConnectionTimeout,LoginFailure.ClientStartupFailure,LoginFailure.NetworkFailure,LoginFailure.ClientCrash})
        {
            var resetGeneration=resetPolicy.Begin(settings,0);resetPolicy.Fail(resetGeneration,resetFailure,1);
            Check(!resetPolicy.CanResetFailedClient(resetGeneration,false),"Failed client cannot close before recovery claim "+resetFailure);
            resetPolicy.TryClaimRecovery(resetPolicy.NextRetry,false,out _);
            Check(resetPolicy.CanResetFailedClient(resetGeneration,false),"Claimed temporary failure may reset owned client "+resetFailure);
            Check(!resetPolicy.CanResetFailedClient(resetGeneration,true)&&!resetPolicy.CanResetFailedClient(resetGeneration-1,false),"Ready and stale attempts forbid reset "+resetFailure);
            resetPolicy.Stop();Check(!resetPolicy.CanResetFailedClient(resetGeneration,false),"Stop revokes reset "+resetFailure);
        }
        var persistent = new LoginRecoveryPolicy();
        long clock = 0;
        var persistentGeneration = persistent.Begin(new LoginRecoveryOptions(true, MaximumAttempts: 2) { KeepReconnecting = true }, clock);
        for (int i = 0; i < 8; i++)
        {
            persistent.Fail(persistentGeneration, LoginFailure.NetworkFailure, clock);
            Check(persistent.Stage == LoginStage.Retrying, "Persistent temporary failure remains recoverable " + i);
            var due = persistent.NextRetry;
            Check(!persistent.TryClaimRecovery(due - 1, false, out _), "Backoff cannot be skipped " + i);
            if (persistent.Attempt == 2) Check(due - clock >= 300000, "Exhausted batch opens circuit for five minutes");
            Check(persistent.TryClaimRecovery(due, false, out _) && persistent.RestartAfterRecovery(persistentGeneration, due), "Next bounded batch advances " + i);
            clock = due; persistentGeneration = persistent.Generation;
        }
        Check(persistent.TotalAttempts == 9 && persistent.Attempt <= 2, "Total counter survives bounded batches");
        persistent.Fail(persistentGeneration, LoginFailure.InvalidCredentials, clock);
        Check(persistent.Stage == LoginStage.ManualInterventionRequired, "Persistence cannot retry invalid credentials");
        persistentGeneration = persistent.Begin(new LoginRecoveryOptions(true) { KeepReconnecting = true }, clock);
        persistent.Fail(persistentGeneration, LoginFailure.NetworkFailure, clock); persistent.Stop();
        Check(!persistent.TryClaimRecovery(long.MaxValue, false, out _) && !persistent.Advance(persistentGeneration, LoginStage.Ready, clock), "Stop during circuit wait invalidates pending generation");
        long generation = policy.Begin(settings, 0);
        Check(policy.Advance(generation, LoginStage.ConnectingGateway, 1000) && policy.Deadline == 61000, "Delayed client startup receives a separate gateway deadline");
        Check(policy.TrySubmitAuthentication(generation, 2000) && !policy.TrySubmitAuthentication(generation, 2001), "One authentication submission per generation");
        policy.Advance(generation, LoginStage.ConnectingAgent, 3000); policy.Advance(generation, LoginStage.WaitingForCharacter, 4000);
        policy.Advance(generation, LoginStage.SelectingCharacter, 5000); policy.Advance(generation, LoginStage.WaitingForReady, 6000);
        policy.CheckTimeout(7000, true); Check(policy.Stage == LoginStage.Ready && policy.Deadline == 0, "Normal login completes Ready and invalidates phase timeout");
        policy.CheckTimeout(999999, true); Check(!policy.TryClaimRecovery(999999, true, out _), "Stale timeout cannot recover or close a Ready session");
        foreach (var stage in new[] { LoginStage.StartingClient, LoginStage.ConnectingGateway, LoginStage.Authenticating, LoginStage.WaitingForCharacter, LoginStage.WaitingForReady })
        {
            generation = policy.Begin(settings, 0); policy.Advance(generation, stage, 1000);
            long deadline = policy.Deadline; policy.Advance(generation, stage, 2000);
            Check(policy.Deadline == deadline, "Duplicate event does not extend deadline " + stage);
            policy.CheckTimeout(deadline, false);
            Check(policy.Stage == LoginStage.Retrying && policy.FailedStage == stage, "Phase timeout classified with failed stage " + stage);
        }
        foreach (var failure in new[] { LoginFailure.ClientCrash, LoginFailure.NetworkFailure, LoginFailure.ClientStartupFailure, LoginFailure.GatewayUnavailable, LoginFailure.Maintenance })
        {
            generation = policy.Begin(settings, 0); policy.Fail(generation, failure, 100);
            Check(!policy.TryClaimRecovery(9999, false, out _) && policy.TryClaimRecovery(10100, false, out _), "Temporary failure respects backoff " + failure);
            Check(policy.RestartAfterRecovery(generation, 10200) && policy.Attempt == 2 && policy.Generation != generation, "Retry creates isolated generation " + failure);
            Check(!policy.Advance(generation, LoginStage.Ready, 10300), "Late callback rejected " + failure);
        }
        foreach (var failure in new[] { LoginFailure.InvalidCredentials, LoginFailure.Banned, LoginFailure.VerificationRequired, LoginFailure.AuthenticationRejected, LoginFailure.CharacterSelectionFailed, LoginFailure.SingleAttemptLimit })
        {
            generation = policy.Begin(settings, 0); policy.Fail(generation, failure, 100);
            Check(policy.Stage == LoginStage.ManualInterventionRequired && !policy.TryClaimRecovery(999999, false, out _), "No retry for terminal outcome " + failure);
        }
        generation = policy.Begin(settings with { MaximumAttempts = 2 }, 0); policy.Fail(generation, LoginFailure.NetworkFailure, 100);
        policy.TryClaimRecovery(10100, false, out _); policy.RestartAfterRecovery(generation, 10200);
        policy.Fail(policy.Generation, LoginFailure.NetworkFailure, 10300);
        Check(policy.Attempt == 2 && policy.Stage == LoginStage.ManualInterventionRequired, "Maximum attempts includes initial attempt");
        generation = policy.Begin(settings, 0); policy.Fail(generation, LoginFailure.ClientCrash, 10); policy.Stop();
        Check(!policy.TryClaimRecovery(999999, false, out _) && !policy.Advance(generation, LoginStage.Ready, 999999), "STOP cancels retry and old callbacks");
        generation = policy.Begin(settings, 0); policy.Advance(generation, LoginStage.Queued, 10); policy.CheckTimeout(999999, false);
        Check(policy.Stage == LoginStage.Queued, "Official queue is not a stalled-login timeout");
        generation = policy.Begin(settings, 0); policy.DelayAuthentication(generation, 100000, 1000); policy.CheckTimeout(61000, false);
        Check(policy.Stage == LoginStage.LoginDelay && policy.TrySubmitAuthentication(generation, 101000), "Configured login delay is not mistaken for an authentication timeout");
        generation = policy.Begin(new LoginRecoveryOptions(), 0); policy.Fail(generation, LoginFailure.ClientCrash, 100);
        Check(policy.Stage == LoginStage.ManualInterventionRequired, "Reconnect disabled by default");
        var owner = Guid.NewGuid(); var identity = new OwnedClientIdentity(42, 1234, "E:\\Synthetic\\client.exe", owner);
        Check(ClientRecoveryOwnership.Matches(identity, identity, owner, false), "Mock exclusively owned failed client matches");
        Check(!ClientRecoveryOwnership.Matches(identity, identity with { ProcessId = 43 }, owner, false), "Other client PID cannot be closed");
        Check(!ClientRecoveryOwnership.Matches(identity, identity with { StartTimeUtcTicks = 9999 }, owner, false), "Reused PID cannot be closed");
        Check(!ClientRecoveryOwnership.Matches(identity, identity with { Owner = Guid.NewGuid() }, owner, false), "Another bot session owner cannot be closed");
        Check(!ClientRecoveryOwnership.Matches(identity, identity, owner, true), "Connected Ready client cannot be closed");
        Check(!ClientManager.CloseOwnedForRecovery(identity, true, CancellationToken.None, () => true).GetAwaiter().GetResult(), "Offline host refuses even a requested force close");
        var force = typeof(ClientManager).GetMethod("CanForceClose", BindingFlags.Static | BindingFlags.NonPublic);
        bool CanForce(bool allowed, bool disconnected, bool responding) => (bool)force.Invoke(null,
            new object[] { allowed, (Func<bool>)(() => disconnected), (Func<bool>)(() => responding) });
        Check(!CanForce(false, true, false) && !CanForce(false, true, true), "Confirmed disconnect cannot override force-close opt-out");
        Check(CanForce(true, true, true) && CanForce(true, false, false) && !CanForce(true, false, true),
            "Force close still requires confirmed disconnect or an unresponsive client");
        var trackedProcess = typeof(ClientManager).GetField("_process", BindingFlags.Static | BindingFlags.NonPublic);
        var savedProcess = trackedProcess.GetValue(null);
        using var retiredClient = new Process();
        using var replacementClient = new Process();
        try
        {
            trackedProcess.SetValue(null, retiredClient);
            Check(ClientManager.IsCurrentClientProcess(retiredClient), "Exit notification belongs to the tracked process");
            trackedProcess.SetValue(null, replacementClient);
            Check(!ClientManager.IsCurrentClientProcess(retiredClient)
                && ClientManager.IsCurrentClientProcess(replacementClient), "Queued exit cannot be attributed to replacement client");
        }
        finally { trackedProcess.SetValue(null, savedProcess); }
        Check(!PacketManager.SendIfCurrent(new Packet(0x610A), new Proxy(), null), "Offline or stale connection cannot receive a delayed login request");
        var callback = new AwaitCallback(_ => AwaitCallbackResult.Success, 0xB021); using var cts = new CancellationTokenSource(); cts.Cancel();
        callback.AwaitResponseAsync(1000, cts.Token).GetAwaiter().GetResult();
        typeof(AwaitCallback).GetMethod("Invoke", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(callback, new object[] { new Packet(0xB021) });
        Check(callback.IsClosed && !callback.IsCompleted && !callback.HasTimedOut, "Cancelled movement callback cannot succeed on late acknowledgement");
        Settings(); Scripts(); BotLifetime(); SpawnTypes(); UiDispatch();
        Check(TownReturnConditions.InventoryFull(true, true, true, true, false), "Full inventory requests the existing return path");
        Check(!TownReturnConditions.InventoryFull(true, true, true, true, true), "Full inventory in town cannot start another return");
        Check(!TownReturnConditions.InventoryFull(false, true, true, true, false), "Disconnected full inventory cannot use return scroll");
        Check(TownReturnConditions.LowPotions(true, true, true, true, false, 5, 5), "Low-potion boundary includes exact configured threshold");
        Check(!TownReturnConditions.LowPotions(true, true, true, true, false, 6, 5), "Enough potions do not trigger return");
        Check(!TownReturnConditions.LowPotions(true, false, true, true, false, 0, 5), "STOP prevents low-potion return");
        if (args.Length > 1) LoopFlags(args[1]);
        Console.WriteLine("LOGIN_TRAINING_OFFLINE_PASS checks=" + _checks + "; mock sessions/process identities; no login, client launch, NPC transaction or movement sent");
        return 0;
    }

    private static void Settings()
    {
        ProfileManager.Add("SyntheticLoginA"); ProfileManager.SetSelectedProfile("SyntheticLoginA"); GlobalConfig.Load();
        GlobalConfig.Set("FunSRO.Login.AutoReconnect", true); GlobalConfig.Set("FunSRO.Login.MaximumAttempts", 3); GlobalConfig.Save(); GlobalConfig.Load();
        Check(GlobalConfig.Get("FunSRO.Login.AutoReconnect", false) && GlobalConfig.Get("FunSRO.Login.MaximumAttempts", 0) == 3, "Reconnect options save and reload");
        ProfileManager.Add("SyntheticLoginB"); ProfileManager.SetSelectedProfile("SyntheticLoginB"); GlobalConfig.Load();
        Check(!GlobalConfig.Get("FunSRO.Login.AutoReconnect", false), "Another profile retains default disabled reconnect");
        PlayerConfig.Load("SyntheticBow"); PlayerConfig.Set("FunSro.Walkback.File", "Synthetic/TownA.rbs"); PlayerConfig.Save();
        PlayerConfig.Load("SyntheticWizard"); Check(PlayerConfig.Get("FunSro.Walkback.File", "") == "", "Character training script paths are isolated");
        PlayerConfig.Set("FunSro.Walkback.File", "Synthetic/TownB.rbs"); PlayerConfig.Save(); PlayerConfig.Load("SyntheticBow");
        Check(PlayerConfig.Get("FunSro.Walkback.File", "") == "Synthetic/TownA.rbs", "Original character script path reloads unchanged");
    }

    private sealed class Command : IScriptCommand
    {
        public string Name { get; set; }
        public bool IsBusy { get; private set; }
        public Dictionary<string, string> Arguments => new();
        public Func<bool> Run;
        public bool Execute(string[] arguments = null) { IsBusy = true; try { return Run(); } finally { IsBusy = false; } }
        public void Stop() { IsBusy = false; }
    }

    private static void Scripts()
    {
        var history = new List<string>(); bool failMove = false, npcFailure = false;
        var handlers = new List<IScriptCommand>();
        foreach (var name in new[] { "town", "move", "train", "return", "npc" })
        { var captured = name; handlers.Add(new Command { Name = name, Run = () => { history.Add(captured); return !(captured == "move" && failMove || captured == "npc" && npcFailure); } }); }
        typeof(ScriptManager).GetProperty("CommandHandlers").SetValue(null, handlers);
        Kernel.Bot = new Bot { Running = true }; Ready(true);
        void Run(params string[] lines) { history.Clear(); ScriptManager.Load(lines); ScriptManager.RunScript(false); }
        Run("town", "move", "train"); Check(ScriptManager.LastRunSucceeded && history.SequenceEqual(new[] { "town", "move", "train" }), "Mock town-to-training waypoints preserve command order");
        Run("return", "npc", "move", "train"); Check(ScriptManager.LastRunSucceeded && history.Count == 4, "Mock return / town services / walkback cycle completes");
        failMove = true; Run("move", "train"); Check(!ScriptManager.LastRunSucceeded && history.Count == 1, "Failed or stuck mock movement cannot advance to training"); failMove = false;
        npcFailure = true; Run("npc", "move", "train"); Check(!ScriptManager.LastRunSucceeded && history.Count == 1, "NPC failure halts route before further movement"); npcFailure = false;
        Run("invalid-waypoint-command", "train"); Check(!ScriptManager.LastRunSucceeded && history.Count == 0, "Invalid command cannot report successful route");
        Run("# comment", "  move   ", "\ttrain"); Check(ScriptManager.LastRunSucceeded && history.SequenceEqual(new[] { "move", "train" }), "Legacy comments, spaces and tabs maintain script compatibility");
        handlers.Add(new Command { Name = "disconnect", Run = () => { Ready(false); return true; } });
        Run("disconnect", "train"); Check(!ScriptManager.LastRunSucceeded && history.Count == 0, "Connection loss stops subsequent script actions"); Ready(true);
        using var entered = new ManualResetEventSlim();
        var waitType = typeof(ScriptManager).Assembly.GetType("FunSro.Core.Components.Scripting.Commands.WaitScriptCommand", true);
        var wait = (IScriptCommand)Activator.CreateInstance(waitType, true); handlers.Add(wait);
        handlers.Add(new Command { Name = "signal", Run = () => { entered.Set(); return true; } });
        ScriptManager.Load(new[] { "signal", "wait 10000", "train" });
        var task = Task.Run(() => ScriptManager.RunScript(false)); Check(entered.Wait(1000), "Mock script reached cancellable wait");
        Thread.Sleep(30); ScriptManager.RunScript(false); ScriptManager.Load(new[] { "train" });
        var timer = Stopwatch.StartNew(); ScriptManager.Stop();
        Check(task.Wait(1500) && timer.ElapsedMilliseconds < 1500 && !ScriptManager.Running && !wait.IsBusy, "STOP interrupts wait and releases execution lease");
        Check(!ScriptManager.LastRunSucceeded, "Cancelled script never reports completion");
        Run("town", "train"); Check(ScriptManager.LastRunSucceeded, "Next explicit script can run after cancellation");
        Run("wait -1", "train"); Check(!ScriptManager.LastRunSucceeded, "Negative infinite wait is rejected");
        Run("wait not-a-number", "train"); Check(!ScriptManager.LastRunSucceeded, "Malformed wait is rejected");
        ScriptManager.Load(Path.Combine(Kernel.UserPath, "missing-script.rbs")); Check(ScriptManager.Commands == null && !ScriptManager.LastRunSucceeded, "Missing script cannot reuse previous commands or success");
        var buy = (IScriptCommand)Activator.CreateInstance(typeof(ScriptManager).Assembly.GetType("FunSro.Core.Components.Scripting.Commands.BuyScriptCommand", true), true);
        ShoppingManager.Enabled = false;
        var buyTimer = Stopwatch.StartNew(); Check(buy.Execute(new[] { "SYNTHETIC_NPC" }) && buyTimer.ElapsedMilliseconds < 500, "Disabled shopping is a no-op without an infinite Finished wait");
        Check(!ShoppingManager.TrySelectNPC("SYNTHETIC_NPC"), "Offline NPC selection cannot use an existing unrelated target");
        var invalidMove = (IScriptCommand)Activator.CreateInstance(typeof(ScriptManager).Assembly.GetType("FunSro.Core.Components.Scripting.Commands.MoveScriptCommand", true), true);
        Check(!(bool)invalidMove.GetType().GetMethod("ExecuteMove", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(invalidMove, new object[] { new[] { "NaN", "0", "0", "1", "1" } }) && !invalidMove.IsBusy, "NaN waypoint rejected by actual coordinate parser without movement");
        Ready(false);
    }

    private static void SpawnTypes()
    {
        var field = typeof(SpawnManager).GetField("_entities", BindingFlags.NonPublic | BindingFlags.Static);
        var original = field.GetValue(null);
        var pet = (FunSro.Core.Objects.Spawn.SpawnedCos)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FunSro.Core.Objects.Spawn.SpawnedCos)); pet.UniqueId = 12;
        var monster = (FunSro.Core.Objects.Spawn.SpawnedMonster)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FunSro.Core.Objects.Spawn.SpawnedMonster)); monster.UniqueId = 13;
        try
        {
            field.SetValue(null, new List<FunSro.Core.Objects.Spawn.SpawnedEntity> { pet, monster });
            Check(!SpawnManager.TryGetEntity<FunSro.Core.Objects.Spawn.SpawnedMonster>(12, out _), "Pet UID queried as Monster returns false without InvalidCastException");
            Check(SpawnManager.TryGetEntity<FunSro.Core.Objects.Spawn.SpawnedMonster>(13, out var found) && ReferenceEquals(found, monster), "Actual Monster typed lookup remains intact");
            Check(!SpawnManager.TryGetEntity<FunSro.Core.Objects.Spawn.SpawnedCos>(13, out _), "Monster UID queried as Pet returns false without cast");
            int events = 0; FunSro.Core.Event.EventManager.SubscribeEvent("OnTargetDefeated", new Action<uint>(_ => events++));
            CombatEvidence.Hit(new FunSro.Core.Objects.Action(), 12, 10, true); CombatEvidence.Death(12);
            Check(events == 0, "Real CombatEvidence ignores pet hit/death without crediting a kill");
        }
        finally { field.SetValue(null, original); }
    }

    public static int LoopOnly(string[] args) { LoopFlags(args[0]); Console.WriteLine("LOOP_STOP_PASS checks=" + _checks); return 0; }

    private static void LoopFlags(string release)
    {
        var assembly = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(release), "Data", "Bots", "FunSro.Training.dll"));
        var type = assembly.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        foreach (var name in new[] { "_waitingForTownSkipDelay", "_waitingForReverseTeleport", "_returnBlocked", "_autoRouteRetryPending" })
        {
            var loop = Activator.CreateInstance(type, true);
            type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(loop, true);
            Check((bool)type.GetProperty("SuppressTraining").GetValue(loop), "Native loop suppresses training during " + name);
            type.GetMethod("Stop").Invoke(loop, null);
            Check(!(bool)type.GetProperty("SuppressTraining").GetValue(loop), "Native loop STOP clears " + name);
        }
        var town = Activator.CreateInstance(type, true);
        type.GetProperty("TownscriptRunning").SetValue(town, true); type.GetMethod("Stop").Invoke(town, null);
        Check(!(bool)type.GetProperty("TownscriptRunning").GetValue(town), "Native loop STOP clears town-script running flag");
    }

    private sealed class UiFixture : Control
    {
        public int Count, WrongThread;
        public void Receive() { if (InvokeRequired) WrongThread++; Count++; }
    }

    private static void UiDispatch()
    {
        using var form = new Form { Text = "FunSRO Offline Event Dispatch Test" };
        using var view = new UiFixture(); form.Controls.Add(view); form.Show(); _ = view.Handle;
        FunSro.Core.Event.EventManager.SubscribeEvent("SyntheticUiEvent", new System.Action(view.Receive));
        Task.Run(() => Parallel.For(0, 10, _ => FunSro.Core.Event.EventManager.FireEvent("SyntheticUiEvent"))).Wait();
        var deadline = Environment.TickCount64 + 2000;
        while (view.Count < 10 && Environment.TickCount64 < deadline) { Application.DoEvents(); Thread.Sleep(1); }
        Check(view.Count == 10 && view.WrongThread == 0, "Concurrent event deliveries execute sequentially on the actual UI thread");
        view.Count = 0; FunSro.Core.Event.EventManager.SubscribeEvent("OnLoadCharacter", new System.Action(view.Receive));
        var oldProxy = Kernel.Proxy;
        Task.Run(() => FunSro.Core.Event.EventManager.FireEvent("OnLoadCharacter")).Wait();
        Kernel.Proxy = new Proxy(); Application.DoEvents();
        Check(view.Count == 0, "Queued old-session character UI callback is discarded");
        Kernel.Proxy = oldProxy;
        FunSro.Core.Event.EventManager.SubscribeEvent("OnAgentServerDisconnected", new System.Action(view.Receive));
        Task.Run(() => FunSro.Core.Event.EventManager.FireEvent("OnAgentServerDisconnected")).Wait();
        Kernel.Proxy = new Proxy(); Application.DoEvents();
        Check(view.Count == 0, "Queued old disconnect cannot stop a replacement session");
        Kernel.Proxy = oldProxy;
    }

    private sealed class FakeBot : IBotbase
    {
        public int Starts, Ticks; public string Author => "Synthetic"; public string Description => "Offline fixture"; public string Name => "Synthetic"; public string Title => "Synthetic"; public string Version => "0"; public bool Enabled { get; set; } public Control View => null; public Area Area => default;
        public void Initialize() { } public void Translate() { } public void Enable() { } public void Disable() { }
        public void Start() => Interlocked.Increment(ref Starts); public void Stop() { } public void Tick() => Interlocked.Increment(ref Ticks);
    }

    private static void BotLifetime()
    {
        var bot = new Bot(); var fake = new FakeBot(); bot.SetBotbase(fake); Kernel.Bot = bot;
        Kernel.OfflineMode = false; Ready(true); // No transport exists; only the mock botbase executes.
        Parallel.Invoke(bot.Start, bot.Start); Thread.Sleep(150); Check(fake.Starts == 1, "Concurrent Start creates one training worker");
        Ready(false); int before = fake.Ticks; Thread.Sleep(150); Check(fake.Ticks == before, "Disconnected training never ticks or executes movement");
        bot.Stop(); Thread.Sleep(150); Ready(true); bot.Start(); Thread.Sleep(150);
        Check(fake.Starts == 2 && bot.Running, "Explicit restart uses a new cancellation generation");
        bot.Stop(); Thread.Sleep(150); before = fake.Ticks; Thread.Sleep(150); Check(!bot.Running && fake.Ticks == before, "Old worker cannot resume after STOP");
        Ready(false); Kernel.OfflineMode = true;
    }
}
