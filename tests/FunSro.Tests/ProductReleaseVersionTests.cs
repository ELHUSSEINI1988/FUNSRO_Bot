using System;
using FunSro.Core.Update;
using Xunit;

namespace FunSro.Tests;

public class ProductReleaseVersionTests
{
    private static int Compare(string left, string right) =>
        new ProductReleaseVersion(left).CompareTo(new ProductReleaseVersion(right));

    [Theory]
    [InlineData("0.1.0")]
    [InlineData("2.11.1")]
    [InlineData("0.1.0-beta.3")]
    [InlineData("1.0.0-rc.1")]
    [InlineData("10.20.30-alpha")]
    public void Constructor_AcceptsSemVer(string value)
    {
        Assert.NotNull(new ProductReleaseVersion(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("01.0.0")]
    [InlineData("v1.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-beta..1")]
    public void Constructor_RejectsInvalidValues(string value)
    {
        Assert.Throws<ArgumentException>(() => new ProductReleaseVersion(value));
    }

    [Fact]
    public void Stable_OutranksPrerelease()
    {
        Assert.True(Compare("1.0.0", "1.0.0-beta.1") > 0);
        Assert.True(Compare("1.0.0-beta.1", "1.0.0") < 0);
    }

    [Fact]
    public void Stable_EqualsItself()
    {
        Assert.Equal(0, Compare("2.11.1", "2.11.1"));
    }

    [Fact]
    public void CoreNumbers_AreComparedNumerically()
    {
        Assert.True(Compare("2.0.0", "1.99.99") > 0);
        Assert.True(Compare("0.2.0", "0.10.0") < 0);
    }

    [Fact]
    public void Prerelease_NumbersCompareAsIntegers()
    {
        Assert.True(Compare("1.0.0-beta.2", "1.0.0-beta.10") < 0);
    }

    [Fact]
    public void Prerelease_NumericIdentifierSortsBeforeAlpha()
    {
        Assert.True(Compare("1.0.0-1", "1.0.0-alpha") < 0);
    }

    [Fact]
    public void Prerelease_ShorterSetSortsFirst()
    {
        Assert.True(Compare("1.0.0-alpha", "1.0.0-alpha.1") < 0);
    }

    [Fact]
    public void Prerelease_AlphaOrderingIsOrdinal()
    {
        Assert.True(Compare("1.0.0-alpha", "1.0.0-beta") < 0);
    }
}
