using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

public class AlexandriaRecordedApproachTests
{
    [Fact]
    public void RecordedApproachKeepsOriginalLeadingMovesAndNeverRunsServices()
    {
        string[] lines = { "// recorded route", "move 722 428 863 48 90", "move 767 327 863 48 90",
            "buy NPC_SD_M_AREA_POTION", "move 873 386 863 48 90" };
        Assert.Equal(new[] { lines[1], lines[2] }, ProductionWorldTravelRuntime.RecordedWalkPrefix(lines));
    }

    [Theory]
    [InlineData("buy NPC_SD_M_AREA_POTION")]
    [InlineData("teleport STORE_SD_GATE1 248")]
    [InlineData("move invalid")]
    public void UnexpectedFirstCommandCannotBecomeAnApproach(string command)
    {
        Assert.Empty(ProductionWorldTravelRuntime.RecordedWalkPrefix(new[] { command, "move 722 428 863 48 90" }));
    }
}
