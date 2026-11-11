using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Skill;
using FunSro.Core.Objects.Spawn;

namespace InstanceProbe;

// Executes only our compiled assemblies, synthetic model objects and read-only PK2 data.
internal static class FunSroProbe
{
    private static int _checks;
    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException("FAIL " + name);
        _checks++;
        Console.WriteLine("PASS " + name);
    }

    public static int Run(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("funsro <game-directory> <isolated-user-directory> <build-directory>");
        Kernel.OfflineMode = true;
        Kernel.UserPath = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(Kernel.UserPath);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            ProfileManager.Add("ExpBase");
            ProfileManager.SetSelectedProfile("ExpBase");
            GlobalConfig.Load();
            GlobalConfig.Set("FunSro.SilkroadDirectory", Path.GetFullPath(args[0]));
            GlobalConfig.Set("FunSro.Game.ClientType", GameClientType.Rigid);
            Game.ClientType = GameClientType.Rigid;
            Game.ReferenceManager = new ReferenceManager();
            Check(Game.InitializeArchiveFiles(), "Original media/data PK2 opened read-only");
            using var worker = new BackgroundWorker { WorkerReportsProgress = true };
            Game.ReferenceManager.Load(9, worker);
            var data = Game.ReferenceManager;
            Console.WriteLine($"DATA version={data.VersionInfo.Version} characters={data.CharacterData.Count} items={data.ItemData.Count} skills={data.SkillData.Count}");
            Check(data.VersionInfo.Version == 234, "Client data is version 234");
            Check(data.CharacterData.Count > 0 && data.ItemData.Count > 0 && data.SkillData.Count > 0, "Core reference tables populated");
            foreach (var id in new uint[] { 952, 1385 })
            {
                Check(data.SkillData.ContainsKey(id), "Actual skill record " + id);
                var record = data.SkillData[id];
                Console.WriteLine($"SKILL {id} code={record.Basic_Code} level={record.Basic_Level} mp={record.Consume_MP} reuse={record.Action_ReuseDelay}");
            }
            Check(data.SkillData[1385].Consume_MP == 424, "Buff MP requirement matches approved reference");

            // No online character is queried: these objects belong solely to this process.
            var player = new Player(0) { UniqueId = 1234, Mana = 100 };
            typeof(Game).GetProperty(nameof(Game.Player)).SetValue(null, player);
            var fixture = new RefSkill { ID = uint.MaxValue, Basic_Code = "FIXTURE", Basic_Activity = 1,
                Action_ReuseDelay = 9000, Consume_MP = 424, Params = new List<int>() };
            data.SkillData.Add(fixture.ID, fixture);
            var skill = new SkillInfo(fixture.ID, true);
            skill.SetCoolDown(10000);
            Check(!skill.CanBeCasted, "Insufficient MP rejects skill");
            player.Mana = 424;
            Check(skill.CanBeCasted, "Exact MP boundary permits skill decision");
            skill.Update();
            Check(skill.HasCooldown && !skill.CanBeCasted, "Duplicate cast blocked by cooldown");
            skill.SetCoolDown(10000);
            Check(!skill.HasCooldown, "Expired cooldown permits subsequent decision");

            var training = Assembly.LoadFrom(Path.Combine(args[2], "Data", "Bots", "FunSro.Training.dll"));
            TestCombatEvidence();
            var textFixture = new Dictionary<string, string> { ["FunSro.Training.Main.GroupBox.checkUseMount"] = "اختبار" };
            Check(LanguageManager.TryResolveControlText(textFixture, "FunSro.Training.Main.GroupBox.FlowLayoutPanel.checkUseMount", out var translated) && translated == "اختبار", "Legacy hierarchy resolves unambiguous same-form translation");
            textFixture["FunSro.Training.Main.Panel.checkUseMount"] = "ambiguous";
            Check(!LanguageManager.TryResolveControlText(textFixture, "FunSro.Training.Main.GroupBox.FlowLayoutPanel.checkUseMount", out _), "Ambiguous translation never guesses another control");
            Check(!LanguageManager.TryResolveControlText(new Dictionary<string,string> { ["FunSro.Main.Character.label2"] = "Level" }, "FunSro.Main.GroupBox.label2", out _), "Generic label IDs cannot borrow a different container's translation");
            PlayerConfig.Load("OfflineFixture");
            if (!PlayerConfig.GetConfigurations().Contains("TrainingReview")) Check(PlayerConfig.CreateConfiguration("TrainingReview"), "Create isolated Training test configuration");
            Check(PlayerConfig.SelectConfiguration("TrainingReview"), "Select isolated Training test configuration");
            PlayerConfig.SetArray("FunSro.Skills.Attacks_0", new uint[] { 952 });
            PlayerConfig.Set("FunSro.Skills.Imbue", 1385); PlayerConfig.Set("FunSro.Area.Radius", 15); PlayerConfig.Save();
            PlayerConfig.Load("OfflineFixture");
            Check(PlayerConfig.SelectedConfiguration == "TrainingReview" && PlayerConfig.Get<int>("FunSro.Area.Radius") == 15 && PlayerConfig.Get<int>("FunSro.Skills.Imbue") == 1385,
                "Training configuration selection radius and Imbue persist across reload");
            foreach (var reference in data.CharacterData.Values.Where(r => r.TypeID2 == 2 && r.TypeID3 == 1 && r.Level <= 5 && r.CodeName.Contains("MANG", StringComparison.Ordinal)).Take(12))
                Console.WriteLine($"TRIAL_MONSTER_REFERENCE id={reference.ID} code={reference.CodeName} level={reference.Level}");
            var actualMangyang = data.CharacterData[1933];
            var trialPolicy = training.GetType("FunSro.Training.BoundedTrainingPolicy", true);
            bool ActualAllowed(string code) => (bool)trialPolicy.GetMethod("AllowsMonster").Invoke(null, new object[] { code, (int)actualMangyang.Level, MonsterRarity.General });
            Check(new SpawnedMonster(actualMangyang.ID).IsMob && ActualAllowed(actualMangyang.CodeName), "Real v234 Mangyang record1933 passes trial filter");
            Check(!ActualAllowed("MOB_CH_MANGYANG") && !ActualAllowed("MOB_EVE_GM_MANGNYANG"), "Misspelled and event monster codes fail closed");
            TestBoundedTraining(training);
            var policy = training.GetType("FunSro.Training.Bundle.TownBuffPolicy", true);
            bool Allowed(SkillInfo value, bool all) => (bool)policy.GetMethod("IsAllowedInTown").Invoke(null, new object[] { value, all });
            Check(!Allowed(skill, false), "Non-speed buff excluded from town default");
            fixture.Basic_Code = "SKILL_FIXTURE_MSPEED";
            Check(Allowed(skill, false), "Movement-speed buff permitted by town policy");
            Check(Allowed(null, true) && !Allowed(null, false), "Town policy handles missing skill");

            var list = (List<SpawnedEntity>)typeof(SpawnManager).GetField("_entities", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            list.Add(new SpawnedMonster(0) { UniqueId = 11, Health = 100 });
            list.Add(new SpawnedMonster(0) { UniqueId = 12, Health = 0 });
            list.Add(new SpawnedNpc(0) { UniqueId = 13 });
            list.Add(new SpawnedPlayer(0) { UniqueId = 14 });
            SpawnManager.TryGetEntities<SpawnedMonster>(m => m.HasHealth, out var monsters);
            Check(monsters.Select(m => m.UniqueId).SequenceEqual(new uint[] { 11 }), "Living-monster filter excludes players NPCs and dead monsters");
            Check(SpawnManager.TryRemove(11, out _) && !SpawnManager.Any<SpawnedMonster>(m => m.HasHealth), "Target removal updates model");
            SpawnManager.Clear();
            Check(!SpawnManager.Any<SpawnedMonster>(_ => true), "Spawn cleanup");
            // Synthetic server action body through the actual existing decoder, with no socket.
            var evidenceTarget = new SpawnedMonster(1933) { UniqueId = 77, Health = 10 };
            ((List<SpawnedEntity>)typeof(SpawnManager).GetField("_entities", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Add(evidenceTarget);
            bool exactEvidence = false;
            FunSro.Core.Event.EventManager.SubscribeEvent("OnTrainingCombatEvidence",
                new Action<uint, uint, uint, int, bool, long>((action, id, targetId, damage, dead, stamp) =>
                    exactEvidence = action == 21 && id == 952 && targetId == 77 && damage == 12 && dead && stamp > 0));
            var body = new Packet(0xB070);
            body.WriteByte(1); body.WriteByte(1); body.WriteUInt(77);
            body.WriteByte((byte)(ActionHitStateFlag.Damage | ActionHitStateFlag.Dead));
            body.WriteByte(1); body.WriteByte(12); body.WriteByte(0); body.WriteByte(0); body.WriteInt(0);
            body.Lock(); body.SeekRead(0, SeekOrigin.Begin);
            var accepted = new FunSro.Core.Objects.Action { Id = 21, SkillId = 952, ExecutorId = player.UniqueId, TargetId = 77 };
            CombatEvidence.Accept(accepted);
            // Delayed B071 contains only action ID/target/flags, not executor or skill.
            new FunSro.Core.Objects.Action { Id = 21, TargetId = 77, Flag = ActionStateFlag.Attack }.ReadPacket(body);
            Check(exactEvidence, "Delayed B071 decoder resolves acknowledged B070 action to own skill/damage/death");
            Check(evidenceTarget.State.LifeState == LifeState.Dead, "Synthetic decoder death flag updates native target state");
            SpawnManager.Clear();

            var inventory = new InventoryItemCollection(4);
            var item = new InventoryItem { ItemId = 1, Slot = 1 };
            inventory.Add(item);
            Check(inventory.Contains((byte)1) && inventory.FreeSlots == 3, "Inventory slot accounting");
            inventory.RemoveAt(1);
            Check(inventory.Count == 0 && inventory.FreeSlots == 4, "Inventory removal accounting");

            foreach (var component in new[] { "Target.TargetBundle", "Attack.AttackBundle", "Buff.BuffBundle",
                "Protection.ProtectionBundle", "Movement.MovementBundle", "Loot.LootBundle" })
            {
                var type = training.GetType("FunSro.Training.Bundle." + component, true);
                Check(type.GetMethod("Invoke") != null && type.GetMethod("Refresh") != null && type.GetMethod("Stop") != null,
                    "Engine contract preserved: " + component);
            }
            var targetType = training.GetType("FunSro.Training.Bundle.Target.TargetBundle", true);
            var target = Activator.CreateInstance(targetType, true);
            targetType.GetMethod("Refresh").Invoke(target, null);
            targetType.GetMethod("Stop").Invoke(target, null);
            Check(true, "Target engine lifecycle refresh/stop");
            PlayerConfig.Set("FunSro.Training.checkAttackWeakerFirst", false);
            var obsoleteTarget = new SpawnedMonster(1933) { UniqueId = 501, Health = 100 };
            var replacementTarget = new SpawnedMonster(1933) { UniqueId = 502, Health = 100 };
            obsoleteTarget.State.LifeState = LifeState.Alive; replacementTarget.State.LifeState = LifeState.Alive;
            // Exercise the real subscriber gate before any botbase/item lookup.
            var inventoryPlugin = Assembly.LoadFrom(Path.Combine(args[2], "Data", "Plugins", "FunSro.Inventory.dll"));
            var itemSubscriber = inventoryPlugin.GetType("FunSro.Inventory.Subscriber.UseItemAtTrainplaceSubscriber", true);
            var itemFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var itemOwner = itemSubscriber.GetField("_itemUseOwner", itemFlags);
            var itemDeadline = itemSubscriber.GetField("_nextItemUseTick", itemFlags);
            var itemTick = itemSubscriber.GetMethod("OnTick", itemFlags);
            typeof(Game).GetProperty(nameof(Game.Ready)).SetValue(null, true);
            Kernel.Bot = new Bot { Running = true }; // No botbase: early gating must prevent its dereference.
            itemOwner.SetValue(null, Kernel.Proxy?.Server);
            itemDeadline.SetValue(null, long.MaxValue);
            itemTick.Invoke(null, null);
            Check((int)itemSubscriber.GetField("_busy", itemFlags).GetValue(null) == 0,
                "Native item reuse defers subscriber before item lookup and releases busy guard");
            itemDeadline.SetValue(null, 0L);
            bool reachedAfterGate = false;
            try { itemTick.Invoke(null, null); }
            catch (TargetInvocationException ex) when (ex.InnerException is NullReferenceException) { reachedAfterGate = true; }
            Check(reachedAfterGate && (int)itemSubscriber.GetField("_busy", itemFlags).GetValue(null) == 0,
                "Expired native item deadline resumes normal path; exception still releases guard");
            itemOwner.SetValue(null, new object()); itemDeadline.SetValue(null, long.MaxValue);
            try { itemTick.Invoke(null, null); } catch (TargetInvocationException ex) when (ex.InnerException is NullReferenceException) { }
            Check((long)itemDeadline.GetValue(null) == 0,
                "New connection does not inherit previous session item reuse deadline");
            typeof(Game).GetProperty(nameof(Game.Ready)).SetValue(null, false);
            Kernel.Bot = new Bot { Running = true };
            // A training run starts with a refreshed bundle; Stop() above left the defer list unset.
            targetType.GetMethod("Refresh").Invoke(target, null);
            // Invoke() re-resolves the selected id against the spawn model, so both targets must exist.
            var spawnEntities = (List<SpawnedEntity>)typeof(SpawnManager)
                .GetField("_entities", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            spawnEntities.Add(obsoleteTarget);
            spawnEntities.Add(replacementTarget);
            var blacklistField = targetType.GetField("_blacklist", BindingFlags.Instance | BindingFlags.NonPublic);
            bool IsBlacklisted(uint uniqueId) =>
                blacklistField.GetValue(target) is System.Collections.IDictionary blacklist && blacklist.Contains(uniqueId);
            // A native obstacle rejection arrives as an event and is queued for the next training tick,
            // never handled on the packet thread.
            Game.SelectedEntity = obsoleteTarget;
            FunSro.Core.Event.EventManager.FireEvent("OnTrainingTargetRejected", 501u);
            // A replacement selected before that tick must survive the rejection raised for the old target.
            Game.SelectedEntity = replacementTarget;
            targetType.GetMethod("Invoke").Invoke(target, null);
            Check(ReferenceEquals(Game.SelectedEntity, replacementTarget) && IsBlacklisted(501),
                "Queued obstacle event cannot clear the replacement target and defers the old one");
            // The same rejection, with the reported target still selected, must deselect and defer it.
            spawnEntities.Remove(replacementTarget);
            Game.SelectedEntity = obsoleteTarget;
            FunSro.Core.Event.EventManager.FireEvent("OnTrainingTargetRejected", 501u);
            targetType.GetMethod("Invoke").Invoke(target, null);
            Check(Game.SelectedEntity == null && IsBlacklisted(501),
                "Obstacle rejection deselects and defers the target it was raised for");
            spawnEntities.Add(replacementTarget);
            targetType.GetMethod("Stop").Invoke(target, null); targetType.GetMethod("Refresh").Invoke(target, null);
            Game.SelectedEntity = replacementTarget; targetType.GetMethod("Invoke").Invoke(target, null);
            Check(ReferenceEquals(Game.SelectedEntity,replacementTarget) && !IsBlacklisted(501), "Stop/Refresh discards queued obstacle from previous run");
            spawnEntities.Remove(obsoleteTarget);
            spawnEntities.Remove(replacementTarget);
            Game.SelectedEntity = null;
            var attackType = training.GetType("FunSro.Training.Bundle.Attack.AttackBundle", true);
            attackType.GetMethod("Invoke").Invoke(Activator.CreateInstance(attackType, true), null);
            Check(true, "Attack engine does nothing without selected target");
            using var cancelledUse = new System.Threading.CancellationTokenSource(); cancelledUse.Cancel();
            Check(!new InventoryItem { ItemId = uint.MaxValue, Slot = 55 }.Use(cancelledUse.Token), "Stop cancellation blocks ordinary item use before reference lookup or packet submission");
            // Native B074 recurring action must fence the real bundle before skill selection.
            var activeTarget = new SpawnedMonster(1933) { UniqueId = 9876, Health = 100 };
            activeTarget.State.LifeState = LifeState.Alive;
            var collisionFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(SpawnedEntity).GetField("_lastCollisionTick", collisionFlags).SetValue(activeTarget, Kernel.TickCount);
            typeof(SpawnedEntity).GetField("_lastCollisionResult", collisionFlags).SetValue(activeTarget, false);
            Game.SelectedEntity = activeTarget; player.State.LifeState = LifeState.Alive;
            PlayerConfig.Set("FunSro.Training.checkBoxDontFollowMobs", false);
            PlayerConfig.Set("FunSro.Skills.checkUseTeleportSkill", false);
            PlayerConfig.Set("FunSro.Skills.checkUseDefaultAttack", true);
            typeof(SkillManager).GetField("_baseSkills", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new uint[] { 1 });
            SkillManager.LastCastedSkillId = 1385; SkillManager.ImbueSkill = null;
            var actionStateType = typeof(Game).Assembly.GetType("FunSro.Core.Network.Handler.Agent.Action.ActionCommandStateResponse", true);
            void State(byte kind, byte recurring) { var packet = new Packet(0xB074); packet.WriteByte(kind); packet.WriteByte(recurring); packet.Lock(); actionStateType.GetMethod("Invoke").Invoke(Activator.CreateInstance(actionStateType), new object[] { packet }); }
            var bundle = Activator.CreateInstance(attackType, true);
            // IsCurrent() requires the running bot's own live token, not just Running = true.
            Kernel.Bot.TokenSource = new System.Threading.CancellationTokenSource();
            void Tick() { attackType.GetField("_lastTick", collisionFlags).SetValue(bundle, Kernel.TickCount - 1000); try { attackType.GetMethod("Invoke").Invoke(bundle, null); } catch (TargetInvocationException ex) { Console.Error.WriteLine(ex.InnerException); throw; } }
            State(1, 1); SkillManager.Skills = null; // selection sentinel: must never be reached while busy
            Tick(); Tick(); Tick();
            Check(player.InAction, "Recurring native action blocks repeated selection/cast without clearing server state");
            State(2, 0);
            SkillManager.Skills = new Dictionary<MonsterRarity, List<SkillInfo>> { [MonsterRarity.General] = new() };
            int basicRequests = 0;
            FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>((message, _) => { if(message.StartsWith("Normal Attacking to: 9876")) basicRequests++; }));
            Tick();
            Check(!player.InAction && basicRequests == 1, "Native action completion releases bundle for exactly one next attack decision");
            State(1, 1); Kernel.Bot = new Bot { Running = true, TokenSource = new System.Threading.CancellationTokenSource() };
            attackType.GetField("_lastRequestedTarget", collisionFlags).SetValue(bundle, (uint)123);
            attackType.GetField("_actionPlayer", collisionFlags).SetValue(bundle, player);
            attackType.GetField("_actionOwner", collisionFlags).SetValue(bundle, null);
            int cancelAttempts = 0;
            FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>((message, _) => { if(message.StartsWith("[Attack] Target changed during action:")) cancelAttempts++; }));
            Tick();
            Check(cancelAttempts == 1 && !Kernel.Bot.Running && player.InAction, "Changed target requests one native cancel; missing ACK stops without falsifying action state");
            Tick();
            Check(cancelAttempts == 1, "Unknown cancellation outcome cannot issue a second cancellation or cast");
            attackType.GetField("_lastRequestedTarget", collisionFlags).SetValue(bundle, (uint)123);
            attackType.GetField("_actionPlayer", collisionFlags).SetValue(bundle, new object());
            Tick();
            Check(cancelAttempts == 1, "Prior player/session cannot cancel current native action");
            State(2, 0);
            Kernel.Bot = new Bot { Running = true, TokenSource = new System.Threading.CancellationTokenSource() };
            // The status line now fires only after a confirmed submission, which an offline probe can
            // never produce. The debug line is the last point before submission, so it is the hook for
            // simulating a target change during the attack decision.
            int selectionChange = 0;
            FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>((message, _) => {
                if (selectionChange != 0 && message.StartsWith("Normal Attacking to: 9876"))
                    Game.SelectedEntity = selectionChange == 1 ? null : replacementTarget;
            }));
            selectionChange = 1; Game.SelectedEntity = activeTarget; Tick();
            Check(basicRequests == 2 && Game.SelectedEntity == null && Kernel.Bot.Running,
                "Target lost during the attack decision is not resubmitted and does not stop Training");
            selectionChange = 2; Game.SelectedEntity = activeTarget; Tick();
            Tick();
            Check(basicRequests == 3 && ReferenceEquals(Game.SelectedEntity, replacementTarget),
                "Replacement target is preserved and cannot inherit previous attack decision");
            selectionChange = 0;
            // Replay network deselection racing the actual busy-action bundle. No socket or cast.
            State(1, 1); Kernel.Bot = new Bot { Running = true, TokenSource = new System.Threading.CancellationTokenSource() };
            attackType.GetField("_lastRequestedTarget", collisionFlags).SetValue(bundle, (uint)0);
            using (var raceStop = new System.Threading.CancellationTokenSource())
            {
                var races = System.Threading.Tasks.Task.Run(() => {
                    while (!raceStop.IsCancellationRequested) { Game.SelectedEntity = activeTarget; Game.SelectedEntity = null; }
                });
                try { for (int i = 0; i < 100000; i++) Tick(); }
                finally { raceStop.Cancel(); races.GetAwaiter().GetResult(); }
            }
            Check(player.InAction && basicRequests == 3, "Concurrent target removal never throws or clears native action or submits another attack");
            State(2, 0);
            Game.SelectedEntity = null; Tick();
            Check(basicRequests == 3, "Stopped/cleared target cannot request a further attack");

            Kernel.Bot = new Bot();
            Game.Start();
            Check(!Game.Started && Kernel.Proxy == null, "Offline game start cannot create proxy");
            Kernel.Bot.Start();
            Check(!Kernel.Bot.Running, "Offline bot start blocked");
            Check(!ClientManager.Start().GetAwaiter().GetResult(), "Offline client launch blocked before loader");
            bool blocked = false;
            try { new Proxy().Start(39998, "127.0.0.1", 1); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "Direct proxy startup blocked in offline mode");
            PacketManager.SendPacket(null, PacketDestination.Server);
            Check(true, "Packet path returns before accessing payload in offline mode");
            Kernel.SingleLoginAttempt = true;
            Check(Kernel.TryBeginLoginAttempt(), "First automated login reservation allowed");
            Check(!Kernel.TryBeginLoginAttempt(), "Repeated automated login reservation rejected");
            Console.WriteLine("FUNSRO_OFFLINE_PASS checks=" + _checks);
            return 0;
        }
        finally
        {
            Game.MediaPk2?.Dispose();
            Game.DataPk2?.Dispose();
            InstanceManager.Release();
        }
    }

    private static void TestCombatEvidence()
    {
        var ledger = new CombatEvidenceLedger();
        Check(!ledger.Death(7, 10).defeated, "HP zero / death alone cannot credit a kill");
        ledger.Accept(1, 952, 7, 20);
        Check(ledger.Resolve(1, 7, 21) == 952 && ledger.Resolve(1, 8, 21) == 0, "Acknowledged action matches exact monster UID");
        var passive = ledger.Hit(1, 7, 12, false, 22);
        Check(passive.defeated && !passive.credited, "Passive monster death plus own damage is defeated, not credited");
        Check(!ledger.Death(7, 23).defeated, "Duplicate HP/state death cannot double count");
        var fatal = ledger.Hit(1, 7, 12, true, 24);
        Check(!fatal.defeated && fatal.credited && !ledger.Hit(1, 7, 12, true, 25).credited, "Late own fatal hit upgrades credit only once");
        Check(!ledger.Hit(999, 8, 12, true, 26).credited, "Unknown action cannot claim another player's kill");
        ledger.Accept(2, 952, 8, 30);
        Check(!ledger.Hit(2, 8, 0, true, 31).credited, "Zero damage is not kill evidence");
        Check(!ledger.Hit(2, 8, 12, true, 120031).credited, "Stale action rejected");
        ledger.Reset();
        Check(ledger.Resolve(1, 7, 40) == 0 && !ledger.Death(7, 40).defeated, "Session reset prevents stale combat attribution");
        ledger.Accept(3, 952, 9, 50);
        Check(ledger.Hit(3, 9, 20, true, 51).credited, "Attributed fatal action credits a passive monster");
        ledger.Spawn(9);
        Check(ledger.Resolve(3, 9, 52) == 0 && !ledger.Death(9, 52).defeated, "UID reuse discards old action and requires fresh damage evidence");
    }

    private static void TestBoundedTraining(Assembly training)
    {
        var type = training.GetType("FunSro.Training.BoundedTrainingPolicy", true);
        bool Allowed(string code, int level, MonsterRarity rarity) => (bool)type.GetMethod("AllowsMonster").Invoke(null, new object[] { code, level, rarity });
        Check(Allowed("MOB_CH_MANGNYANG", 1, MonsterRarity.General) && Allowed("MOB_CH_MANGNYANG", 1, MonsterRarity.Champion), "Known low-level Mangyang normal/champion accepted");
        Check(!Allowed("MOB_CH_MANGNYANG", 1, MonsterRarity.Giant) && !Allowed("MOB_CH_MANGNYANG", 6, MonsterRarity.General), "Giant and excessive level rejected");
        Check(!Allowed("CHAR_CH_MAN", 1, MonsterRarity.General) && !Allowed("NPC_CH_POTION", 1, MonsterRarity.General), "Player and NPC records excluded from trial classification");
        object Create() => Activator.CreateInstance(type, new object[] { 1000L });
        string Reason(object policy, long time, bool identity = true, bool ready = true, int hp = 100, int mp = 1000)
            => (string)type.GetMethod("StopReason").Invoke(policy, new object[] { time, identity, ready, hp, mp });
        int Kills(object policy) => (int)type.GetProperty("ConfirmedKills").GetValue(policy);
        void Record(object policy, uint skill, uint target, int damage, bool dead, bool allowed)
            => type.GetMethod("Record").Invoke(policy, new object[] { skill, target, damage, dead, allowed });
        var p = Create();
        Check(Reason(p, 1000) == null, "Trial begins within bounded state without executing an action");
        Check(Reason(p, 16000) == "FirstCombatNotProvenWithin15Seconds", "No proof stops first trial at fifteen seconds");
        Record(p, 1385, 1, 10, true, true);
        Record(p, 952, 1, 10, true, false);
        Record(p, 952, 1, 0, true, true);
        Check(Kills(p) == 0, "Wrong skill, unknown target and zero damage cannot establish a kill");
        Record(p, 952, 1, 10, false, true);
        Check(Kills(p) == 0, "Server damage without death cannot establish a kill");
        Record(p, 952, 1, 10, true, true);
        Check(Kills(p) == 1 && (bool)type.GetProperty("AdvancedStage").GetValue(p), "First confirmed death permits bounded second stage");
        Record(p, 952, 1, 10, true, true);
        Check(Kills(p) == 1, "Duplicate death is not counted twice");
        Check(Reason(p, 45999) == null && Reason(p, 46000) == "45SecondDeadline", "Second stage retains absolute forty-five-second deadline");
        Check(Reason(p, 2000, false) == "IdentityLost", "Training stops on identity loss");
        Check(Reason(p, 2000, true, false) == "WorldNotReady", "Training stops when world is no longer ready");
        Check(Reason(p, 2000, true, true, 69) == "HpBelow70Percent", "Training HP protection threshold");
        Check(Reason(p, 2000, true, true, 100, 67) == "InsufficientAttackMP", "Training MP protection threshold");
        Record(p, 952, 2, 10, true, true);
        Record(p, 952, 3, 10, true, true);
        Check(Reason(p, 2000) == "ThreeConfirmedKills", "Distinct third confirmed target ends trial");
        var cancelled = Create();
        type.GetMethod("Cancel").Invoke(cancelled, null);
        Record(cancelled, 952, 1, 10, true, true);
        Check(Reason(cancelled, 2000) == "Cancelled" && Kills(cancelled) == 0, "Cancelled trial rejects late combat evidence");
    }
}



