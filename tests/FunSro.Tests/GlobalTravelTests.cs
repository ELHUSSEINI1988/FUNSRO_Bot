using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

public class GlobalTravelTests
{
    [Theory]
    [InlineData(-192f, -192f, 134, 91)]
    [InlineData(-384f, -384f, 133, 90)]
    [InlineData(-8256f, -2496f, 92, 79)]
    public void WorldBoundaryCoordinatesUseCanonicalRegionAndZeroOffset(float x, float y, byte regionX, byte regionY)
    {
        var position = new Position(x, y);
        Assert.Equal(regionX, position.Region.X);
        Assert.Equal(regionY, position.Region.Y);
        Assert.Equal(0f, position.XOffset);
        Assert.Equal(0f, position.YOffset);
        Assert.Equal(x, position.X);
        Assert.Equal(y, position.Y);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void EqualCoordinatesInAnotherWorldOrLayerAreNotTrainingArrival(short world, short layer)
    {
        var center = new Position((Region)20316, 284, 1207, -411);
        var area = new Area("Training", center, 100);
        var other = center;
        other.WorldId = world;
        other.LayerId = layer;
        Assert.False(area.ContainsTrainingPosition(other));
    }

    [Fact]
    public void AdjacentOverworldSectorInsideRadiusRemainsTrainingArrival()
    {
        var center = new Position(-8255, -2370);
        var area = new Area("Training", center, 100);
        var other = new Position(-8257, -2370);
        Assert.NotEqual(center.Region.Id, other.Region.Id);
        Assert.True(area.ContainsTrainingPosition(other));
    }
}
