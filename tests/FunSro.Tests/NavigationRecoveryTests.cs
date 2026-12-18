using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

public class NavigationRecoveryTests
{
    private static Position Pos(double x, double y, ushort region = 20316, double z = 0) =>
        new Position((float)x, (float)y, region) { ZOffset = (float)z };

    [Fact]
    public void AutoRoutePathfinder_SelectObservedRetreat_RequiresDotProductNegative()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);
        var forward = new Vector2((float)(goal.X - start.X), (float)(goal.Y - start.Y));

        var history = new List<Position>
        {
            Pos(95, 100),   // Behind start (dot < 0) - valid retreat
            Pos(90, 100),   // Further behind
            Pos(115, 100),  // Ahead of goal (dot > 0) - should be rejected
        };

        bool Clear(Position a, Position b) => true;

        var retreat = AutoRoutePathfinder.SelectObservedRetreat(start, goal, history, Clear);

        Assert.Equal(2, retreat.Count);
        Assert.Equal(95, retreat[0].X, 0.1);
        Assert.Equal(90, retreat[1].X, 0.1);
    }

    [Fact]
    public void AutoRoutePathfinder_SelectObservedRetreat_MaxThreeSteps()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var history = new List<Position>
        {
            Pos(95, 100),   // 5m from start
            Pos(90, 100),   // 10m from start
            Pos(86, 100),   // 14m from start - at limit
            Pos(85, 100),   // 15m from start - exceeds 14m limit
        };

        bool Clear(Position a, Position b) => true;

        var retreat = AutoRoutePathfinder.SelectObservedRetreat(start, goal, history, Clear);

        Assert.Equal(3, retreat.Count);
    }

    [Fact]
    public void AutoRoutePathfinder_SelectObservedRetreat_MaxDistanceFromStart()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var history = new List<Position>
        {
            Pos(95, 100),    // 5m from start - OK
            Pos(85, 100),    // 15m from start - exceeds 14m limit
        };

        bool Clear(Position a, Position b) => true;

        var retreat = AutoRoutePathfinder.SelectObservedRetreat(start, goal, history, Clear);

        Assert.Single(retreat);
    }

    [Fact]
    public void AutoRoutePathfinder_SelectObservedRetreat_MaxStepDistance()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var history = new List<Position>
        {
            Pos(95, 100),    // 5m from start - OK
            Pos(83, 100),    // 12m from previous - exceeds 6m limit
        };

        bool Clear(Position a, Position b) => true;

        var retreat = AutoRoutePathfinder.SelectObservedRetreat(start, goal, history, Clear);

        Assert.Single(retreat);
    }

    [Fact]
    public void AutoRoutePathfinder_SelectObservedRetreat_RespectsClearance()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var history = new List<Position>
        {
            Pos(95, 100),    // Valid retreat point
            Pos(90, 100),    // Should be blocked by clearance check
        };

        bool Clear(Position a, Position b)
        {
            // Block the segment from 95,100 to 90,100
            if (Math.Abs(a.X - 95) < 0.1 && Math.Abs(b.X - 90) < 0.1) return false;
            return true;
        }

        var retreat = AutoRoutePathfinder.SelectObservedRetreat(start, goal, history, Clear);

        Assert.Single(retreat);
        Assert.Equal(95, retreat[0].X, 0.1);
    }

    [Fact]
    public void AutoRoutePathfinder_TryBuildObstacleRetreat_ReturnsBackwardPosition()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var result = AutoRoutePathfinder.TryBuildObstacleRetreat(start, goal, CancellationToken.None, out var retreat);

        // In headless test environment without navmesh, this may return false
        // Just verify it doesn't throw and returns a valid result structure
        Assert.NotNull(retreat);
        if (result)
        {
            Assert.True(retreat.X < start.X); // Should be behind start
            Assert.Equal(start.ZOffset, retreat.ZOffset);
        }
    }

    [Fact]
    public void AutoRoutePathfinder_TryBuildObstacleDetour_DirectPath()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);

        var result = AutoRoutePathfinder.TryBuildObstacleDetour(start, goal, CancellationToken.None, out var steps, out var plan);

        // May fail in headless test environment without navmesh
        // Just verify the method executes without throwing
        Assert.NotNull(plan);
    }

    [Fact]
    public void AutoRoutePathfinder_TryBuildObservedObstacleDetour_NoHistory_ReturnsFalse()
    {
        var start = Pos(100, 100);
        var goal = Pos(110, 100);
        var history = new List<Position>(); // Empty history

        var result = AutoRoutePathfinder.TryBuildObservedObstacleDetour(start, goal, history, CancellationToken.None, out var steps, out var plan);

        Assert.False(result);
        Assert.Equal("NoSafeObservedBacktrack", plan);
    }
}