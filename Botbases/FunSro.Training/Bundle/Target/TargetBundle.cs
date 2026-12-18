using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Extensions;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Training.Bundle.Target;

internal class TargetBundle : IBundle
{
    private const int BLACKLIST_TIMEOUT = 240_000;

    #region Fields

    private sealed record DeferredTarget(int Tick, SpawnedEntity Actor, Position Location);
    private Dictionary<uint, DeferredTarget> _blacklist;
    private Dictionary<uint, DeferredTarget> _failedApproaches;
    private int _pendingObstacleTarget;

    #endregion Fields

    #region Constructor

    public TargetBundle()
    {
        SubscribeEvents();
    }

    #endregion Constructor

    #region Methods

    private void SubscribeEvents()
    {
        // Consume only the target attributed by the native request fence.
        EventManager.SubscribeEvent("OnTrainingTargetRejected", new System.Action<uint>(target =>
        {
            if (Kernel.Bot?.Running == true)
                System.Threading.Interlocked.Exchange(ref _pendingObstacleTarget, unchecked((int)target));
        }));
    }

    internal static bool KeepDeferred(int age, bool sameActor, bool positionBound, double displacement)
        => age < (positionBound ? 240000 : BLACKLIST_TIMEOUT) && (!positionBound || sameActor && displacement < 5);

    internal const long FailedApproachRetentionMs = 240000;

    internal static bool KeepFailedApproach(int ageMs, bool sameActor, bool sameRegion,
        double displacement, bool hasNewEvidence)
    {
        if (hasNewEvidence) return false;
        if (!sameActor) return false;
        if (!sameRegion) return false;
        if (ageMs < 0) return false;
        if (ageMs >= FailedApproachRetentionMs) return false;
        if (displacement >= 5) return false;
        return true;
    }

    private bool IsDeferred(SpawnedEntity target)
        => _blacklist?.TryGetValue(target.UniqueId, out var entry) == true
            && KeepDeferred(Kernel.TickCount - entry.Tick, ReferenceEquals(entry.Actor, target),
                entry.Actor != null, entry.Location.DistanceTo(target.Position));

    internal bool IsCorridorBlocked(SpawnedEntity target)
    {
        if (_failedApproaches == null || target == null) return false;
        if (!_failedApproaches.TryGetValue(target.UniqueId, out var entry)) return false;
        var kept = KeepFailedApproach(Kernel.TickCount - entry.Tick, ReferenceEquals(entry.Actor, target),
            entry.Location.Region.Id == target.Position.Region.Id,
            entry.Location.DistanceTo(target.Position), false);
        if (!kept) return false;
        var failed = new CorridorAdmission.FailedApproach
        {
            MonsterId = target.UniqueId,
            RegionId = target.Position.Region.Id,
            TargetX = target.Position.X,
            TargetY = target.Position.Y,
            SessionGeneration = 0,
            ApproachKey = "target-approach-" + target.UniqueId,
            FailedAt = entry.Tick,
            HasNewEvidence = false,
        };
        return CorridorAdmission.IsExcluded(failed, target.UniqueId, target.Position.Region.Id,
            target.Position.X, target.Position.Y, 0, false);
    }
    internal void SkipStalledTarget(uint target, string reason = null, SpawnedEntity blocked = null)
    {
        if (Kernel.Bot?.Running != true || target == 0 || target == Game.Player?.UniqueId) return;
        if (_blacklist != null)
        {
            if (_blacklist.Count >= 128 && !_blacklist.ContainsKey(target))
                _blacklist.Remove(_blacklist.MinBy(pair => pair.Value.Tick).Key);
            _blacklist[target] = new(Kernel.TickCount, blocked, blocked?.Position ?? default);
        }
        // Preserve failed-approach evidence independently of target deferral expiry.
        if (_failedApproaches == null)
            _failedApproaches = new Dictionary<uint, DeferredTarget>(8);
        if (_failedApproaches != null)
        {
            if (_failedApproaches.Count >= 128 && !_failedApproaches.ContainsKey(target))
                _failedApproaches.Remove(_failedApproaches.MinBy(pair => pair.Value.Tick).Key);
            _failedApproaches[target] = new(Kernel.TickCount, blocked, blocked?.Position ?? default);
        }
        if (Game.SelectedEntity?.UniqueId == target) Game.SelectedEntity = null;
        if (reason != null)
            Log.Notify($"[Target] deferred id={target}; at={blocked?.Position}; reason={reason}; selecting a reachable alternative.");
    }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (Game.SelectedEntity is SpawnedMonster selected)
        {
            if (IsDeferred(selected)) Game.SelectedEntity = null;
            else if (IsCorridorBlocked(selected)) Game.SelectedEntity = null;
            else if (selected.State.LifeState != LifeState.Alive ||
                !ReferenceEquals(SpawnManager.GetEntity<SpawnedMonster>(selected.UniqueId), selected))
                SkipStalledTarget(selected.UniqueId);
        }
        var blockedTarget = unchecked((uint)System.Threading.Interlocked.Exchange(ref _pendingObstacleTarget, 0));
        if (blockedTarget != 0)
        {
            var rejected = Game.SelectedEntity;
            if (rejected?.UniqueId == blockedTarget)
            {
                if (Bundles.Movement.HandleTargetObstacle(rejected))
                    return;
                Game.SelectedEntity = null;
                Bundles.Movement.LastEntityWasBehindObstacle = true;
            }
            SkipStalledTarget(blockedTarget, "NativeObstacleRejection", rejected?.UniqueId == blockedTarget ? rejected : null);
            Log.Debug($"[Target] Blocked or rejected target {blockedTarget} blacklisted on training tick.");
        }
        _blacklist?.RemoveAll(
            (uniqueId, entry) =>
            {
                var flag = Kernel.TickCount - entry.Tick >= (entry.Actor == null ? BLACKLIST_TIMEOUT : 10000);
                if (flag)
                    Log.Debug($"Removed mob [{uniqueId} from blacklist!");

                return flag;
            }
        );

        var attacker = GetFromCurrentAttackers();
        if (attacker != null && Game.SelectedEntity == null)
        {
            Log.Debug("[TargetBundle] Emergency situation: Attacking the weaker mob first!");

            TrainingTrialGuard.SelectionRequested(attacker);
            if (attacker.TrySelect())
                Bundles.Movement.LastEntityWasBehindObstacle = false;
            else
                SkipStalledTarget(attacker.UniqueId);

            return;
        }

        if (
            attacker != null
            && SpawnManager.TryGetEntity<SpawnedMonster>(Game.SelectedEntity.UniqueId, out var selectedMonster)
            && (byte)attacker.Rarity < (byte)selectedMonster.Rarity
        )
        {
            Log.Debug("[TargetBundle] Emergency situation: Found a weaker mob to attack first, switching target!");

            TrainingTrialGuard.SelectionRequested(attacker);
            if (attacker.TrySelect())
                Bundles.Movement.LastEntityWasBehindObstacle = false;
            else
                SkipStalledTarget(attacker.UniqueId);

            return;
        }

        var warlockModeEnabled = PlayerConfig.Get("FunSro.Skills.checkWarlockMode", false);
        if (warlockModeEnabled && Game.SelectedEntity?.State.HasTwoDots() == true)
            return;

        if (Game.SelectedEntity != null && Game.SelectedEntity is not SpawnedMonster)
            Game.SelectedEntity = null;

        if (Game.SelectedEntity?.State.LifeState == LifeState.Alive)
            return;

        var monster = GetNearestEnemy();
        if (monster == null)
        {
            var obscured = GetNearestEnemy(behindObstacle: true);
            if (obscured != null && !Bundles.Movement.HandleTargetObstacle(obscured))
                SkipStalledTarget(obscured.UniqueId, "ObscuredOrRecoverySourceUnavailable", obscured);
            return;
        }

        if (!Container.Bot.Area.IsInSight(monster))
            return;

        TrainingTrialGuard.SelectionRequested(monster);
        if (monster.TrySelect())
        {
            Bundles.Movement.LastEntityWasBehindObstacle = false;
            Bundles.Movement.ObstacleRecovery.ResetOrbitTracking();
        }
        else
            SkipStalledTarget(monster.UniqueId);
    }

    private SpawnedMonster GetFromCurrentAttackers()
    {
        var attackWeakerFirst = PlayerConfig.Get<bool>("FunSro.Training.checkAttackWeakerFirst");
        if (!attackWeakerFirst || !IsEmergencySituation())
            return null;

        if (
            !SpawnManager.TryGetEntities<SpawnedMonster>(
                e => e.AttackingPlayer && e.State.LifeState == LifeState.Alive && TrainingTrialGuard.Allows(e)
                    && !e.IsBehindObstacle && !IsDeferred(e),
                out var entities
            )
        )
            return null;

        return entities
            .OrderBy(e => (byte)e.Rarity)
            .OrderBy(e => e.Record.Level)
            .OrderByDescending(e => e.Position.DistanceToPlayer())
            .FirstOrDefault();
    }

    private bool IsEmergencySituation()
    {
        return SpawnManager.Any<SpawnedMonster>(e =>
            e.AttackingPlayer && e.State.LifeState == LifeState.Alive && Bundles.Avoidance.AvoidMonster(e.Rarity)
        );
    }

    /// <summary>
    ///     Gets the nearest enemy.
    /// </summary>
    /// <returns></returns>
    private SpawnedMonster GetNearestEnemy(bool behindObstacle = false)
    {
        var warlockModeEnabled = PlayerConfig.Get<bool>("FunSro.Skills.checkWarlockMode");
        var ignorePillar = PlayerConfig.Get<bool>("FunSro.Training.checkBoxDimensionPillar");

        if (
            !SpawnManager.TryGetEntities<SpawnedMonster>(
                m =>
                    TrainingTrialGuard.Allows(m) && m.State.LifeState == LifeState.Alive
                    && //Only alive
                    !(warlockModeEnabled && m.State.HasTwoDots())
                    && //Has two Dots?
                    m.IsBehindObstacle == behindObstacle
                    &&
                    !IsDeferred(m)
                    && //Is not blacklisted
                    (m.AttackingPlayer || !Bundles.Avoidance.AvoidMonster(m.Rarity))
                    && //Is attacking player or shouldn't be avoided
                    Container.Bot.Area.IsInSight(m)
                    && //Is in training area
                    !m.Record.IsPandora
                    && //Isn't pandora box
                    !(m.Record.IsDimensionPillar && ignorePillar)
                    && //Isn't dimension pillar
                    !m.Record.IsSummonFlower,
                out var entities
            )
        )
            return default;

        return entities
            .OrderBy(m => m.Movement.Source.DistanceTo(Container.Bot.Area.Position))
            .OrderBy(m => Bundles.Avoidance.PreferMonster(m.Rarity))
            .OrderByDescending(m => m.AttackingPlayer)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        System.Threading.Interlocked.Exchange(ref _pendingObstacleTarget, 0);
        _blacklist = new Dictionary<uint, DeferredTarget>(8);
        _failedApproaches = new Dictionary<uint, DeferredTarget>(8);
    }

    public void Stop()
    {
        System.Threading.Interlocked.Exchange(ref _pendingObstacleTarget, 0);
        _blacklist = null;
        _failedApproaches = null;
    }

    #endregion Methods
}
