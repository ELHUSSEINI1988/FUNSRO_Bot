using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Regression tests for destination resolution. The old code used
///     <c>Area.Position.X == 0</c> and a current-position fallback to decide whether a
///     training destination existed, which wrongly rejected valid areas whose world X
///     coordinate is zero and could silently navigate toward the player's current position.
///     These tests pin the explicit <see cref="Area.IsValidDestination" /> contract.
/// </summary>
public class TrainingDestinationValidationTests
{
    private static Area DefaultArea => default;

    private static Area ValidArea(float xOffset, float yOffset, ushort regionId = 20316, int radius = 100)
        => new("Training", new Position(new Region(regionId), xOffset, yOffset, 0), radius);

    [Fact]
    public void DefaultAreaIsNotAValidDestination()
    {
        Assert.False(DefaultArea.IsValidDestination());
    }

    [Fact]
    public void AreaWithZeroRegionIsNotAValidDestination()
    {
        var area = ValidArea(0, 0, regionId: 0);
        Assert.False(area.IsValidDestination());
    }

    [Fact]
    public void AreaWithZeroRadiusIsNotAValidDestination()
    {
        var area = ValidArea(0, 0, radius: 0);
        Assert.False(area.IsValidDestination());
    }

    [Fact]
    public void ValidAreaWithZeroWorldXCoordinateIsStillValid()
    {
        // World X == 0 is legitimate (Region 135 with zero offset). The old
        // `Position.X == 0` sentinel would reject this area.
        var area = new Area("Training", new Position(135, 92, 0, 0, 0), 100);
        Assert.Equal(0f, area.Position.X);
        Assert.True(area.IsValidDestination());
    }

    [Fact]
    public void ValidAreaWithNonZeroCoordinatesIsValid()
    {
        Assert.True(ValidArea(960, 760).IsValidDestination());
    }

    [Fact]
    public void ValidAreaWithZeroOffsetsButRealRegionIsValid()
    {
        Assert.True(ValidArea(0, 0, regionId: 20316).IsValidDestination());
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void EqualRegionInAnotherWorldOrLayerIsNotTrainingArrival(short world, short layer)
    {
        var area = ValidArea(284, 1207);
        var other = area.Position;
        other.WorldId = world;
        other.LayerId = layer;
        Assert.False(area.ContainsTrainingPosition(other));
    }

    [Fact]
    public void PlayerInsideSavedRadiusIsTrainingArrival()
    {
        var area = ValidArea(960, 760, radius: 100);
        var inside = new Position(new Region(20316), 960, 770, 0);
        Assert.True(area.ContainsTrainingPosition(inside));
    }

    [Fact]
    public void PlayerOutsideSavedRadiusIsNotTrainingArrival()
    {
        var area = ValidArea(960, 760, radius: 100);
        var outside = new Position(new Region(20316), 960 + 2000, 760, 0);
        Assert.False(area.ContainsTrainingPosition(outside));
    }
}
