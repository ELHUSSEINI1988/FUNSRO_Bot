using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Skill;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Training;

internal static class TrainingTrialGuard
{
    private const string EnabledKey = "FunSRO.Training.BoundedTrial";
    private static readonly object Sync = new();
    private static readonly Dictionary<uint, SpawnedMonster> Selected = new();
    private static BoundedTrainingPolicy _policy;
    private static Timer _timer;
    private static uint _playerId;
    private static bool _initialized;
    private static bool _stopping;
    private static string _runId;
    private static long Now => Environment.TickCount64;
    public static bool Enabled => PlayerConfig.Get(EnabledKey, false);

    private static bool KnownMonster(SpawnedMonster monster) => monster?.Record != null
        && monster.IsMob && BoundedTrainingPolicy.AllowsMonster(monster.Record.CodeName, monster.Record.Level, monster.Rarity);

    public static bool Allows(SpawnedMonster monster) => !Enabled ||
        (KnownMonster(monster) && Container.Bot.Area.IsInSight(monster));

    private static void Evidence(string kind, object data) =>
        Log.Notify("[FunSRO.Trial] " + JsonSerializer.Serialize(new
            { kind, runId = _runId, offline = Kernel.OfflineMode, monotonicMs = Now, utc = DateTimeOffset.UtcNow, botPid = Environment.ProcessId, data }));

    public static void SelectionRequested(SpawnedMonster monster)
    {
        lock (Sync)
            if (_policy != null && !_stopping && Allows(monster))
                Evidence("NativeTargetBundleSelectionRequested", new { targetId = monster.UniqueId, referenceId = monster.Id });
    }

    public static void SkillRequested(SkillInfo skill, uint targetId)
    {
        lock (Sync)
            if (_policy != null && !_stopping)
                Evidence("NativeSkillRequestedNotConfirmation", new { skillId = skill.Id, targetId });
    }

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        EventManager.SubscribeEvent("OnStartBot", Arm);
        EventManager.SubscribeEvent("OnStopBot", Finish);
        EventManager.SubscribeEvent("OnSelectEntity", new Action<SpawnedBionic>(OnSelected));
        EventManager.SubscribeEvent("OnTrainingCombatEvidence", new Action<uint, uint, uint, int, bool, long>(OnHit));
        EventManager.SubscribeEvent("OnAddBuff", new Action<SkillInfo>(buff =>
        {
            if (_policy != null && buff.Id == 1385) Evidence("Buff1385ServerConfirmed", new { skillId = buff.Id });
        }));
        EventManager.SubscribeEvent("OnUpdateEntityHp", new Action<SpawnedBionic>(entity =>
        {
            lock (Sync)
                if (_policy != null && Selected.ContainsKey(entity.UniqueId))
                    Evidence("ServerTargetHP", new { targetId = entity.UniqueId, hp = entity.Health });
        }));
    }

    public static string Prepare()
    {
        if (Kernel.Bot.Running) return "Stop Training before preparing a trial.";
        if (!Game.Ready || Game.Player?.Name != "ExpBase" || Game.ClientType != GameClientType.Rigid)
            return "Requires connected ExpBase / Rigid / Ready.";
        var player = Game.Player;
        var attack = player.Skills?.KnownSkills?.FirstOrDefault(s => s.Id == 952 && s.Enabled);
        var buff = player.Skills?.KnownSkills?.FirstOrDefault(s => s.Id == 1385 && s.Enabled);
        if (attack == null || buff == null) return "Both skills 952 and 1385 must be learned and enabled.";
        if (player.Weapon?.Record?.TypeID4 != 6) return "An equipped bow is required.";
        if (player.GetAmmunitionAmount() <= 0) return "Equipped arrows are required.";
        if (attack.Record.ReqCast_Weapon1 != WeaponType.Bow && attack.Record.ReqCast_Weapon2 != WeaponType.Bow)
            return "Skill 952 does not declare bow compatibility in this GameData.";
        if (player.Mana < attack.Record.Consume_MP + buff.Record.Consume_MP) return "Insufficient MP for the trial.";
        const string configuration = "ExpBase_FirstTraining";
        if (!PlayerConfig.GetConfigurations().Contains(configuration) && !PlayerConfig.CreateConfiguration(configuration))
            return "Cannot create isolated Training configuration.";
        if (!PlayerConfig.SelectConfiguration(configuration)) return "Cannot select Training configuration.";
        var position = player.Position;
        PlayerConfig.Set("FunSro.BotName", "FunSro.Training");
        PlayerConfig.Set("FunSro.Area.Region", position.Region.Id);
        PlayerConfig.Set("FunSro.Area.X", position.XOffset);
        PlayerConfig.Set("FunSro.Area.Y", position.YOffset);
        PlayerConfig.Set("FunSro.Area.Z", position.ZOffset);
        PlayerConfig.Set("FunSro.Area.Radius", 15);
        PlayerConfig.Set("FunSro.Training.radioCenter", true);
        PlayerConfig.Set("FunSro.Training.radioWalkAround", false);
        PlayerConfig.Set("FunSro.Training.checkBoxDontFollowMobs", true);
        PlayerConfig.Set("FunSro.Training.checkUseMount", false);
        PlayerConfig.Set("FunSro.Training.checkUseSpeedDrug", false);
        PlayerConfig.Set("FunSro.Training.checkAutoRoute", false);
        PlayerConfig.Set("FunSro.Training.checkBoxUseReverse", false);
        PlayerConfig.Set("FunSro.Training.checkAttackWeakerFirst", false);
        PlayerConfig.Set("FunSro.Training.checkBerzerkWhenFull", false);
        PlayerConfig.Set("FunSro.Training.checkBerzerkMonsterAmount", false);
        PlayerConfig.Set("FunSro.Training.checkBerzerkAvoidance", false);
        PlayerConfig.Set("FunSro.Training.checkBerserkOnMonsterRarity", false);
        PlayerConfig.Set("FunSro.Skills.checkUseDefaultAttack", false);
        PlayerConfig.Set("FunSro.Skills.checkUseSkillsInOrder", true);
        PlayerConfig.Set("FunSro.Skills.checkBoxNoAttack", false);
        PlayerConfig.Set("FunSro.Skills.checkResurrectParty", false);
        PlayerConfig.Set("FunSro.Skills.checkCastBuffsBetweenAttacks", false);
        PlayerConfig.Set("FunSro.Items.Pickup.DontPickupWhileBotting", true);
        PlayerConfig.Set("FunSro.Items.Pickup.EnableAbilityPet", false);
        PlayerConfig.Set("FunSro.Protection.checkUseHPPotionsPlayer", true);
        PlayerConfig.Set("FunSro.Protection.checkUseMPPotionsPlayer", true);
        PlayerConfig.Set("FunSro.Protection.numPlayerHPPotionMin", 75);
        PlayerConfig.Set("FunSro.Protection.numPlayerMPPotionMin", 40);
        PlayerConfig.Set("FunSro.Protection.checkUseUniversalPills", false);
        PlayerConfig.Set("FunSro.Protection.checkUseAbnormalStatePotion", false);
        PlayerConfig.Set("FunSro.Protection.checkNoHPPotions", false);
        PlayerConfig.Set("FunSro.Protection.checkNoMPPotions", false);
        PlayerConfig.Set("FunSro.Protection.checkIncStr", false);
        PlayerConfig.Set("FunSro.Protection.checkIncInt", false);
        for (int rarity = 0; rarity < 10; rarity++)
            PlayerConfig.SetArray("FunSro.Skills.Attacks_" + rarity, rarity == 0 ? new uint[] { 952 } : Array.Empty<uint>());
        PlayerConfig.SetArray("FunSro.Skills.Buffs", buff.IsImbue ? Array.Empty<uint>() : new uint[] { 1385 });
        PlayerConfig.Set("FunSro.Skills.Imbue", buff.IsImbue ? 1385 : 0);
        PlayerConfig.Set(EnabledKey, true);
        PlayerConfig.Save();
        EventManager.FireEvent("OnRequestCharacterConfigurationSwitch", configuration);
        EventManager.FireEvent("OnSetTrainingArea");
        SpawnManager.TryGetEntities<SpawnedMonster>(m => KnownMonster(m) && m.Position.DistanceTo(position) <= 15, out var mobs);
        Evidence("PreparedNotStarted", new
        {
            character = player.Name, playerId = player.UniqueId, level = player.Level,
            hp = player.Health, maxHp = player.MaximumHealth, mp = player.Mana,
            weapon = player.Weapon.Record.CodeName, region = position.Region.Id,
            x = position.X, y = position.Y, radius = 15, imbue1385 = buff.IsImbue,
            monsters = mobs.Take(16).Select(m => new { id = m.UniqueId, referenceId = m.Id,
                code = m.Record.CodeName, level = m.Record.Level, referenceOrCachedHp = m.Health, distance = m.Position.DistanceTo(position) }).ToArray()
        });
        return "Prepared. User must press START BOT. First proof <=15s; overall <=45s /3 confirmed kills; Stop keeps connection.";
    }

    private static void Arm()
    {
        if (!Enabled || Kernel.Bot.Botbase?.Name != "FunSro.Training") return;
        var player = Game.Player;
        if (!Game.Ready || player?.Name != "ExpBase" || Game.ClientType != GameClientType.Rigid ||
            player.Weapon?.Record?.TypeID4 != 6 || player.GetAmmunitionAmount() <= 0 || player.Mana < 492 ||
            PlayerConfig.SelectedConfiguration != "ExpBase_FirstTraining" ||
            !player.Skills.KnownSkills.Any(s => s.Id == 952 && s.Enabled) ||
            !player.Skills.KnownSkills.Any(s => s.Id == 1385 && s.Enabled) ||
            Container.Bot.Area.Radius > 15 || Container.Bot.Area.Position.DistanceTo(player.Position) > 3)
        {
            Evidence("StartRejected", new { reason = "Prepare profile, bow, learned skills, sufficient MP and current center first." });
            Kernel.Bot.Stop();
            return;
        }
        lock (Sync)
        {
            _timer?.Dispose();
            Selected.Clear();
            _playerId = Game.Player?.UniqueId ?? 0;
            // Force this user-started trial to obtain its own selection acknowledgement.
            Game.SelectedEntity = null;
            _policy = new BoundedTrainingPolicy(Now, !GlobalConfig.Get("FunSRO.Diagnostics.AllowNoTargetWaitTrial", false));
            _stopping = false;
            _runId = Guid.NewGuid().ToString("N");
            Evidence("UserStartedBoundedTraining", new { playerId = _playerId, maxSeconds = 45, maxKills = 3 });
            _timer = new Timer(_ => Check(), null, 0, 100);
        }
    }

    public static bool Check()
    {
        string reason;
        lock (Sync)
        {
            if (_policy == null) return !Enabled;
            if (_stopping) return false;
            var player = Game.Player;
            int hp = player == null || player.MaximumHealth <= 0 ? 0 : (int)(100L * player.Health / player.MaximumHealth);
            reason = _policy.StopReason(Now, player?.Name == "ExpBase" && player.UniqueId == _playerId,
                Game.Ready, hp, player?.Mana ?? 0);
            if (reason == null && Game.SelectedEntity != null &&
                (Game.SelectedEntity is not SpawnedMonster monster || !Allows(monster))) reason = "NonWhitelistedTarget";
            if (reason == null && Container.Bot.Area.Position.DistanceTo(player.Position) > 15) reason = "PlayerLeftTrialArea";
            if (reason == null && player.Weapon?.Record?.TypeID4 != 6) reason = "EquippedBowLost";
            if (reason == null && player.GetAmmunitionAmount() <= 0) reason = "NoEquippedArrows";
            if (reason == null) return true;
            _policy.Cancel();
            _stopping = true;
            _timer?.Dispose();
            Evidence("BoundedStop", new { reason, attacks = _policy.ConfirmedAttacks, kills = _policy.ConfirmedKills });
        }
        Kernel.Bot.Stop();
        return false;
    }

    private static void OnSelected(SpawnedBionic entity)
    {
        lock (Sync)
        {
            if (_policy == null || entity is not SpawnedMonster monster || !Allows(monster)) return;
            Selected[monster.UniqueId] = monster;
            Evidence("ServerSelectionConfirmed", new { targetId = monster.UniqueId, referenceId = monster.Id,
                level = monster.Record.Level, hp = monster.Health });
        }
    }

    private static void OnHit(uint actionId, uint skillId, uint targetId, int damage, bool dead, long observedMs)
    {
        lock (Sync)
        {
            if (_policy == null || _stopping || observedMs < _policy.StartedMs) return;
            if (!Selected.TryGetValue(targetId, out var monster))
            {
                SpawnManager.TryGetEntities<SpawnedMonster>(m => m.UniqueId == targetId, out var matches);
                monster = matches.FirstOrDefault();
            }
            bool allowed = monster != null && Allows(monster);
            _policy.Record(skillId, targetId, damage, dead, allowed);
            Evidence("ServerPlayerHitConfirmed", new { actionId, skillId, targetId, damage, dead, allowed, observedMs,
                kills = _policy.ConfirmedKills, advanced = _policy.AdvancedStage });
        }
        Check();
    }

    private static void Finish()
    {
        lock (Sync)
        {
            _timer?.Dispose();
            _timer = null;
            if (_policy != null) Evidence("TrainingStoppedConnectionRetained", new
                { ready = Game.Ready, attacks = _policy.ConfirmedAttacks, kills = _policy.ConfirmedKills });
            _policy = null;
            Selected.Clear();
        }
    }
}
