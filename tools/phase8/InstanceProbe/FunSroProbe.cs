using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TNBot.Core;
using TNBot.Core.Client;
using TNBot.Core.Client.ReferenceObjects;
using TNBot.Core.Components;
using TNBot.Core.Network;
using TNBot.Core.Objects;
using TNBot.Core.Objects.Skill;
using TNBot.Core.Objects.Spawn;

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
            GlobalConfig.Set("TNBot.SilkroadDirectory", Path.GetFullPath(args[0]));
            GlobalConfig.Set("TNBot.Game.ClientType", GameClientType.Rigid);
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
            var player = new Player(0) { Mana = 100 };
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

            var training = Assembly.LoadFrom(Path.Combine(args[2], "Data", "Bots", "TNBot.Training.dll"));
            var policy = training.GetType("TNBot.Training.Bundle.TownBuffPolicy", true);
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

            var inventory = new InventoryItemCollection(4);
            var item = new InventoryItem { ItemId = 1, Slot = 1 };
            inventory.Add(item);
            Check(inventory.Contains((byte)1) && inventory.FreeSlots == 3, "Inventory slot accounting");
            inventory.RemoveAt(1);
            Check(inventory.Count == 0 && inventory.FreeSlots == 4, "Inventory removal accounting");

            foreach (var component in new[] { "Target.TargetBundle", "Attack.AttackBundle", "Buff.BuffBundle",
                "Protection.ProtectionBundle", "Movement.MovementBundle", "Loot.LootBundle" })
            {
                var type = training.GetType("TNBot.Training.Bundle." + component, true);
                Check(type.GetMethod("Invoke") != null && type.GetMethod("Refresh") != null && type.GetMethod("Stop") != null,
                    "Engine contract preserved: " + component);
            }
            var targetType = training.GetType("TNBot.Training.Bundle.Target.TargetBundle", true);
            var target = Activator.CreateInstance(targetType, true);
            targetType.GetMethod("Refresh").Invoke(target, null);
            targetType.GetMethod("Stop").Invoke(target, null);
            Check(true, "Target engine lifecycle refresh/stop");
            var attackType = training.GetType("TNBot.Training.Bundle.Attack.AttackBundle", true);
            attackType.GetMethod("Invoke").Invoke(Activator.CreateInstance(attackType, true), null);
            Check(true, "Attack engine does nothing without selected target");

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
}
