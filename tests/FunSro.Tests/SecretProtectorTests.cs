using System;
using System.Text;
using FunSro.Core.Components;
using Xunit;

namespace FunSro.Tests;

public class SecretProtectorTests
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes(
        "{\"Username\":\"demo\",\"Password\":\"s3cr3t-value\"}");

    [Fact]
    public void Protect_RoundTrips()
    {
        var protectedBytes = SecretProtector.Protect(Payload);

        Assert.True(SecretProtector.IsProtected(protectedBytes));
        Assert.True(SecretProtector.TryUnprotect(protectedBytes, out var roundTripped));
        Assert.Equal(Payload, roundTripped);
    }

    [Fact]
    public void Protect_DoesNotLeavePlaintextInTheOutput()
    {
        var protectedBytes = SecretProtector.Protect(Payload);

        Assert.DoesNotContain("s3cr3t-value", Encoding.UTF8.GetString(protectedBytes));
    }

    [Fact]
    public void Protect_ProducesDifferentCiphertextPerCall()
    {
        // DPAPI salts every blob, so identical secrets must not produce identical files.
        Assert.NotEqual(SecretProtector.Protect(Payload), SecretProtector.Protect(Payload));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { (byte)'F', (byte)'S', (byte)'P', (byte)'1' })]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    public void IsProtected_RejectsUnmarkedData(byte[] data)
    {
        Assert.False(SecretProtector.IsProtected(data));
    }

    [Fact]
    public void IsProtected_RejectsNull()
    {
        Assert.False(SecretProtector.IsProtected(null));
    }

    [Fact]
    public void TryUnprotect_RejectsUnmarkedData()
    {
        Assert.False(SecretProtector.TryUnprotect(Payload, out var plain));
        Assert.Null(plain);
    }

    [Fact]
    public void TryUnprotect_RejectsTamperedPayload()
    {
        var protectedBytes = SecretProtector.Protect(Payload);
        protectedBytes[protectedBytes.Length - 1] ^= 0xFF;

        Assert.False(SecretProtector.TryUnprotect(protectedBytes, out var plain));
        Assert.Null(plain);
    }

    [Fact]
    public void Protect_RejectsEmptyPayload()
    {
        Assert.Throws<ArgumentException>(() => SecretProtector.Protect(Array.Empty<byte>()));
    }

    [Fact]
    public void Protect_RejectsNullPayload()
    {
        Assert.Throws<ArgumentNullException>(() => SecretProtector.Protect(null));
    }
}
