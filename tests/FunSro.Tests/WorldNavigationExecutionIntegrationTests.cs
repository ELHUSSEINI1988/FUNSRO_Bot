using System;
using System.Collections.Generic;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Runs the production <see cref="WorldNavigationExecutor.ExecuteCore" /> control flow
///     through a deterministic runtime. Waypoint/script execution and packet I/O are the
///     only things simulated; step selection, session validation, walk/teleport branching
///     and completion all execute the real production code.
/// </summary>
public class WorldNavigationExecutionIntegrationTests
{
    private sealed class TestRuntime : IWorldTravelRuntime
    {
        public bool Offline;
        public string Actor = "TestPlayer";
        public bool Current = true;
        public bool Ready = true;
        public Position Position;
        public Position Source;
        public bool Moving;
        public ulong Gold = 1_000_000;
        public bool InAction;
        public bool PendingItemUse;
        public object Server = new();
        public bool WalkSucceeds = true;
        public bool SelectNpcSucceeds = true;
        public bool AllowTeleports;
        public bool UnlimitedFees;
        public int Budget;
        public ulong? GoldAfterSelection;
        public int NpcSelections;
        public TeleportOutcome TeleportResult;
        public readonly List<(Position From, Position To)> WalkSegments = new();
        public int TeleportPacketsSent;

        bool IWorldTravelRuntime.Offline => Offline;
        string IWorldTravelRuntime.Actor => Actor;
        bool IWorldTravelRuntime.Current => Current;
        bool IWorldTravelRuntime.Ready => Ready;
        Position IWorldTravelRuntime.PlayerPosition => Position;
        Position IWorldTravelRuntime.MovementSource => Source;
        bool IWorldTravelRuntime.PlayerMoving => Moving;
        ulong IWorldTravelRuntime.PlayerGold => Gold;
        bool IWorldTravelRuntime.PlayerInAction => InAction;
        bool IWorldTravelRuntime.HasPendingItemUse => PendingItemUse;
        object IWorldTravelRuntime.Server => Server;
        int IWorldTravelRuntime.IntConfig(string key, int fallback) =>
            key == "FunSro.Training.NpcTeleportFeeBudget" ? Budget : fallback;
        bool IWorldTravelRuntime.BoolConfig(string key, bool fallback) => key switch
        {
            WorldNavigationPlanner.UnlimitedFeesKey => UnlimitedFees,
            "FunSro.Training.checkAllowNpcTeleports" => AllowTeleports,
            _ => fallback,
        };

        bool IWorldTravelRuntime.PrepareFootTravel(out string error)
        {
            error = null;
            return Current;
        }

        bool IWorldTravelRuntime.RunWalkSegment(Position from, Position to, out string error)
        {
            error = null;
            WalkSegments.Add((from, to));
            if (!WalkSucceeds)
            {
                error = "World walking cancelled/failed; no automatic retry";
                return false;
            }
            Position = to;
            Source = to;
            Moving = false;
            return true;
        }

        bool IWorldTravelRuntime.TrySelectNpc(RefTeleportLink link, out string error)
        {
            NpcSelections++;
            Gold = GoldAfterSelection ?? Gold;
            error = SelectNpcSucceeds ? null : "Native NPC selection not confirmed";
            return SelectNpcSucceeds;
        }

        void IWorldTravelRuntime.SendTeleportPacket(RefTeleportLink link) => TeleportPacketsSent++;

        TeleportOutcome IWorldTravelRuntime.AwaitTeleport(long before, Func<long> serial) => TeleportResult;
    }

    private static Position At(ushort region, float x, float y) => new(new Region(region), x, y, 0);

    [Theory]
    [InlineData(true, 0, 500, 500, true, 1, null)]
    [InlineData(false, 499, 500, 500, false, 0, "preflight blocked")]
    [InlineData(false, 500, 500, 500, true, 1, null)]
    [InlineData(true, 0, 499, 499, false, 0, "Insufficient Gold for NPC Teleport")]
    [InlineData(true, 0, 500, 499, false, 1, "Insufficient Gold for NPC Teleport")]
    public void GateFeePolicyChecksLiveGoldBeforeAnyDispatch(bool unlimited, int budget, int initialGold,
        int goldAfterSelection, bool succeeds, int npcSelections, string failure)
    {
        var saved = Game.ReferenceManager;
        try
        {
            Game.ReferenceManager = new ReferenceManager();
            Game.ReferenceManager.CharacterData.Add(1, new RefObjChar());
            var owner = new RefTeleport { ID = 1, AssocRefObjId = 1, GenRegionID = 25000 };
            var target = new RefTeleport { ID = 2, GenRegionID = 20316 };
            Game.ReferenceManager.TeleportData.AddRange(new[] { owner, target });
            var link = new RefTeleportLink { OwnerTeleport = 1, TargetTeleport = 2, Fee = 500 };
            var plan = new WorldNavigationPlanner.Plan(new()
            {
                new("teleport", owner.GetPosition(), target.GetPosition(), null, link)
            }, 500, null);
            var rt = new TestRuntime
            {
                AllowTeleports = true, UnlimitedFees = unlimited, Budget = budget,
                Gold = (ulong)initialGold, GoldAfterSelection = (ulong)goldAfterSelection,
                TeleportResult = new TeleportOutcome
                {
                    Completed = true, Ready = true, SerialAdvanced = true,
                    Actor = "TestPlayer", ArrivalPosition = target.GetPosition()
                }
            };

            Assert.Equal(succeeds, WorldNavigationExecutor.ExecuteCore(plan, rt, () => rt.TeleportPacketsSent, out var error));
            Assert.Equal(npcSelections, rt.NpcSelections);
            Assert.Equal(succeeds ? 1 : 0, rt.TeleportPacketsSent);
            if (failure != null) Assert.Contains(failure, error);
        }
        finally { Game.ReferenceManager = saved; }
    }

    [Theory]
    [InlineData(2147483648L, null, true)]
    [InlineData(2147483648L, int.MaxValue, false)]
    [InlineData(500L, 500, true)]
    [InlineData(500L, -1, false)]
    [InlineData(-1L, null, false)]
    public void PlannerFeePolicyDistinguishesUncappedFromInvalidOrFinite(long total, int? budget, bool allowed)
        => Assert.Equal(allowed, WorldNavigationPlanner.FitsFeeBudget(total, budget));

    [Fact]
    public void ResolveLinkagePath_FallsBackToVersionedPackageAssetAndPrefersCanonicalPath()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FunSRO-NavLink-" + Guid.NewGuid().ToString("N"));
        var packaged = System.IO.Path.Combine(root, "Data", "Navigation", "Silkroad-NavLink-v0.2.1", "navigation_linkage.json");
        var canonical = System.IO.Path.Combine(root, "Data", "navigation_linkage.json");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(packaged));
            System.IO.File.WriteAllText(packaged, "{}");
            Assert.Equal(System.IO.Path.GetFullPath(packaged), WorldNavigationPlanner.ResolveLinkagePath(root));

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(canonical));
            System.IO.File.WriteAllText(canonical, "{}");
            Assert.Equal(System.IO.Path.GetFullPath(canonical), WorldNavigationPlanner.ResolveLinkagePath(root));
        }
        finally
        {
            if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true);
        }
    }

    private static WorldNavigationPlanner.Plan WalkPlan()
    {
        var start = At(20317, 960, 760);
        var connector = At(20317, 100, 100);
        var destination = At(20316, 960, 960);
        return new WorldNavigationPlanner.Plan(new List<WorldNavigationPlanner.Step>
        {
            new("walk", start, connector, new List<Position> { connector }, null),
            new("walk", connector, destination, new List<Position> { destination }, null),
        }, 0, null);
    }

    [Fact]
    public void WalkRoute_ExecutesEveryStepAndTransitionsRegion()
    {
        var rt = new TestRuntime { Position = At(20317, 960, 760), Source = At(20317, 960, 760) };
        var plan = WalkPlan();

        var result = WorldNavigationExecutor.ExecuteCore(plan, rt, () => 0, out var error);

        Assert.True(result, error);
        Assert.Equal(2, rt.WalkSegments.Count);
        Assert.Equal(20316, rt.Position.Region.Id);
        Assert.Equal(20317, rt.WalkSegments[0].From.Region.Id);
        Assert.Equal(20316, rt.WalkSegments[^1].To.Region.Id);
    }

    [Fact]
    public void AlreadyArrivedWalkStep_IsSkippedWithoutResubmittingMovement()
    {
        var destination = At(20316, 960, 960);
        var rt = new TestRuntime
        {
            Position = destination,
            Source = destination,
            Moving = false,
        };
        var plan = new WorldNavigationPlanner.Plan(new List<WorldNavigationPlanner.Step>
        {
            new("walk", destination, destination, new List<Position> { destination }, null),
        }, 0, null);

        var result = WorldNavigationExecutor.ExecuteCore(plan, rt, () => 0, out _);

        Assert.True(result);
        Assert.Empty(rt.WalkSegments);
    }

    [Fact]
    public void ManualStop_CancelsRemainingWalkAndLeavesNoStaleMovement()
    {
        var rt2 = new StopAfterFirstWalkRuntime();
        var ok = WorldNavigationExecutor.ExecuteCore(WalkPlan(), rt2, () => 0, out var error);
        Assert.False(ok);
        Assert.Contains("Stop", error);
        Assert.Equal(1, rt2.WalkSegments.Count);
    }

    private sealed class StopAfterFirstWalkRuntime : IWorldTravelRuntime
    {
        public readonly List<(Position, Position)> WalkSegments = new();
        private int _walks;
        private Position _pos = At(20317, 960, 760);

        bool IWorldTravelRuntime.Offline => false;
        string IWorldTravelRuntime.Actor => "TestPlayer";
        bool IWorldTravelRuntime.Current => _walks == 0;
        bool IWorldTravelRuntime.Ready => true;
        Position IWorldTravelRuntime.PlayerPosition => _pos;
        Position IWorldTravelRuntime.MovementSource => _pos;
        bool IWorldTravelRuntime.PlayerMoving => false;
        ulong IWorldTravelRuntime.PlayerGold => 1_000_000;
        bool IWorldTravelRuntime.PlayerInAction => false;
        bool IWorldTravelRuntime.HasPendingItemUse => false;
        object IWorldTravelRuntime.Server => new();
        int IWorldTravelRuntime.IntConfig(string k, int f) => f;
        bool IWorldTravelRuntime.BoolConfig(string k, bool f) => f;
        bool IWorldTravelRuntime.PrepareFootTravel(out string e) { e = null; return true; }
        bool IWorldTravelRuntime.RunWalkSegment(Position f, Position t, out string e)
        {
            _walks++;
            WalkSegments.Add((f, t));
            _pos = t;
            e = null;
            return true;
        }
        bool IWorldTravelRuntime.TrySelectNpc(RefTeleportLink l, out string e) { e = null; return true; }
        void IWorldTravelRuntime.SendTeleportPacket(RefTeleportLink l) { }
        TeleportOutcome IWorldTravelRuntime.AwaitTeleport(long b, Func<long> s) => default;
    }

    [Fact]
    public void WalkFailure_DoesNotClaimCompletion()
    {
        var rt = new TestRuntime { Position = At(20317, 960, 760), Source = At(20317, 960, 760), WalkSucceeds = false };
        var plan = WalkPlan();

        var result = WorldNavigationExecutor.ExecuteCore(plan, rt, () => 0, out var error);

        Assert.False(result);
        Assert.Contains("cancelled/failed", error);
    }

    [Fact]
    public void OfflineRuntime_BlocksExecution()
    {
        var rt = new TestRuntime { Offline = true };
        var result = WorldNavigationExecutor.ExecuteCore(WalkPlan(), rt, () => 0, out var error);
        Assert.False(result);
        Assert.Equal("Offline execution blocked", error);
    }
}
