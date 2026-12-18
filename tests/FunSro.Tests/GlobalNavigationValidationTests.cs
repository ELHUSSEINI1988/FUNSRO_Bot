using System;
using System.Collections.Generic;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Deterministic regressions for the global route validator. They use a sight
///     delegate instead of the native NavMesh so they run headless, and the delegate
///     reproduces the native rule that matters here: an empty ray (both ends resolve
///     to the same point) is refused by <c>NavMeshManager.Raycast</c>.
/// </summary>
public class GlobalNavigationValidationTests
{
    private static Position At(ushort region, float localX, float localY, float z) =>
        new((Region)region, localX, localY, z);

    // 26265 = sector (153,102) and 26266 = sector (154,102). Local X 1915 / 5 is the
    // same world X on either side of the native border, so this is a real portal pair.
    private static Position HotanSide(float z) => At(26265, 1915, 30, z);
    private static Position DesertSide(float z) => At(26266, 5, 30, z);

    [Fact]
    public void StaleHeightAtSameSpotIsAHeightResolutionNotARejectedSegment()
    {
        // Town scripts record Z=0, so the caller's Z can differ from the resolved ground.
        var source = HotanSide(0);
        var resolvedSameSpot = HotanSide(-94.373f);
        var arrival = DesertSide(-93.709f);
        var checkedLegs = new List<(Position From, Position To)>();

        bool Sight(Position from, Position to)
        {
            checkedLegs.Add((from, to));
            // Native behaviour for an empty ray: refused, not silently accepted.
            if (from.Region.Id == to.Region.Id && from.DistanceTo(to) < .01) return false;
            return true;
        }

        var route = new List<Position> { resolvedSameSpot, arrival };

        Assert.True(AutoRoutePathfinder.Validate(source, arrival, route, out var error, Sight), error);

        // The height-only leg must not reach the collision check at all; the real
        // cross-region leg must be checked from the resolved point, not the stale Z.
        var leg = Assert.Single(checkedLegs);
        Assert.Equal(26265, leg.From.Region.Id);
        Assert.Equal(-94.373f, leg.From.ZOffset);
        Assert.Equal(26266, leg.To.Region.Id);
    }

    [Fact]
    public void UnverifiedCrossRegionLegIsStillRejected()
    {
        var source = HotanSide(-94.373f);
        var arrival = DesertSide(-93.709f);

        Assert.False(
            AutoRoutePathfinder.Validate(source, arrival, new List<Position> { arrival }, out var error,
                (_, _) => false));
        Assert.Contains("Unverified navigation segment", error, StringComparison.Ordinal);
    }

    [Fact]
    public void SameRegionDisplacementStillRequiresVerification()
    {
        var source = At(26265, 1000, 1000, -106);
        var next = At(26265, 1005, 1000, -106);
        var arrival = At(26266, 5, 30, -93.709f);

        var checkedLegs = 0;
        bool Sight(Position from, Position to)
        {
            checkedLegs++;
            // Only the intra-region leg is unverified; the portal leg would be clear.
            return from.Region.Id != 26265;
        }

        Assert.False(
            AutoRoutePathfinder.Validate(source, arrival, new List<Position> { next, arrival }, out var error,
                Sight));
        Assert.Contains("Unverified navigation segment", error, StringComparison.Ordinal);
        Assert.Equal(1, checkedLegs);
    }

    [Fact]
    public void BorderCrossingIsStillVerified()
    {
        // The skip rule is same-region only. A one-unit crossing between two regions
        // must still be verified even though the 2D span is tiny.
        var source = HotanSide(-94.373f);
        var arrival = DesertSide(-93.709f);
        var checkedLegs = 0;

        Assert.False(
            AutoRoutePathfinder.Validate(source, arrival, new List<Position> { arrival }, out _,
                (_, _) => { checkedLegs++; return false; }));
        Assert.Equal(1, checkedLegs);
    }
}
