using FunSro.Core.Components;
using Xunit;

namespace FunSro.Tests;

public class ItemUseEvidenceTests
{
    [Fact]
    public void Unsent_RecordsTheOutcomeImmediately()
    {
        var attempt = ItemUseEvidence.Unsent(ItemUseOutcome.NotSent);

        Assert.Equal(ItemUseOutcome.NotSent, attempt.Outcome);
        Assert.False(attempt.ResponseTimedOut);
    }

    [Fact]
    public void UnknownObjects_HaveNoTrackedState()
    {
        Assert.False(ItemUseEvidence.HasPending(null));
        Assert.False(ItemUseEvidence.BlocksTrainingSkill(null, allowStaleFellowPotion: true));
        Assert.Equal(0, ItemUseEvidence.LastResponseTick(null));
        Assert.Equal("none", ItemUseEvidence.DescribePending(null));
        Assert.False(ItemUseEvidence.ConfirmTransferredUse(null, null));
    }

    [Fact]
    public void ANewOwner_StartsWithNoPendingUse()
    {
        var owner = new object();

        Assert.False(ItemUseEvidence.HasPending(owner));
        Assert.Equal(0, ItemUseEvidence.LastResponseTick(owner));
        Assert.Equal("none", ItemUseEvidence.DescribePending(owner));
    }
}
