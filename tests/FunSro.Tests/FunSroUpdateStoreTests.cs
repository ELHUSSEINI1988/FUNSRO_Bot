using System;
using System.IO;
using FunSro.Core.Update;
using Xunit;

namespace FunSro.Tests;

public class FunSroUpdateStoreTests
{
    [Fact]
    public void Constructor_RejectsUnknownChannel()
    {
        using var directory = new TempDirectory();

        Assert.Throws<ArgumentException>(() => new FunSroUpdateStore(directory.Path, "public-key", "Nightly"));
    }

    [Fact]
    public void NetworkAccess_IsDisabled()
    {
        using var directory = new TempDirectory();
        var store = new FunSroUpdateStore(directory.Path, "public-key");

        Assert.False(store.NetworkEnabled);
        Assert.Equal("", store.FeedUrl);
        Assert.Equal("Stable", store.Channel);
        Assert.Equal("Beta", new FunSroUpdateStore(directory.Path, "public-key", "Beta").Channel);
    }

    [Fact]
    public void Current_ReturnsNullWhenNothingIsInstalled()
    {
        using var directory = new TempDirectory();
        var store = new FunSroUpdateStore(directory.Path, "public-key");

        Assert.Null(store.Current());
    }

    [Fact]
    public void VerifiedCurrent_ThrowsWhenNothingIsInstalled()
    {
        using var directory = new TempDirectory();
        var store = new FunSroUpdateStore(directory.Path, "public-key");

        Assert.Throws<InvalidOperationException>(() => store.VerifiedCurrent());
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "funsro-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, true);
            }
            catch (IOException)
            {
                // A leftover temp directory must never fail the test run.
            }
        }
    }
}
