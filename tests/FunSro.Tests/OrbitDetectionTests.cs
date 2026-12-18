using System;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Movement;
using Xunit;

namespace FunSro.Tests;

public class OrbitDetectionTests
{
    private static Position Pos(double x, double y, ushort region = 20316) =>
        new Position((float)x, (float)y, region);

    [Fact]
    public void DetectOrbit_CircularMovement_TriggersOrbit()
    {
        var recovery = new LocalObstacleRecovery();
        var goal = Pos(100, 100);
        long now = 1000;

        recovery.DetectOrbit(Pos(50, 50), goal, now, out _);

        for (int i = 1; i <= 12; i++)
        {
            now += 1000;
            double angle = i * 0.5;
            double x = 50 + 2 * Math.Cos(angle);
            double y = 50 + 2 * Math.Sin(angle);
            bool result = recovery.DetectOrbit(Pos(x, y), goal, now, out string reason);
            if (i >= 8)
            {
                Assert.True(result, $"Expected orbit at sample {i}, got reason={reason}");
            }
        }
    }

    [Fact]
    public void DetectOrbit_ProgressingMovement_NoOrbit()
    {
        var recovery = new LocalObstacleRecovery();
        var goal = Pos(100, 100);
        long now = 1000;

        recovery.DetectOrbit(Pos(50, 50), goal, now, out _);

        for (int i = 1; i <= 10; i++)
        {
            now += 1000;
            double x = 50 + i * 5;
            double y = 50;
            bool result = recovery.DetectOrbit(Pos(x, y), goal, now, out string reason);
            Assert.False(result, $"Unexpected orbit at sample {i}: {reason}");
        }
    }

    [Fact]
    public void DetectOrbit_ResetClearsHistory()
    {
        var recovery = new LocalObstacleRecovery();
        var goal = Pos(100, 100);
        long now = 1000;

        recovery.DetectOrbit(Pos(50, 50), goal, now, out _);
        recovery.ResetOrbitTracking();

        bool result = recovery.DetectOrbit(Pos(50, 50), goal, now + 1000, out _);
        Assert.False(result);
    }
}
