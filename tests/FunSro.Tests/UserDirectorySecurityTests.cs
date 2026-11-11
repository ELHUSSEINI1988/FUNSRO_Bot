using System;
using System.IO;
using System.Security.AccessControl;
using FunSro.Core.Components;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Covers the permission hardening of the configuration directory.
/// </summary>
public class UserDirectorySecurityTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "funsro-security-tests", Guid.NewGuid().ToString("N"));

    public UserDirectorySecurityTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Harden_StopsInheritingAndKeepsTheDirectoryWritable()
    {
        var path = Path.Combine(_directory, "user");
        Directory.CreateDirectory(path);

        UserDirectorySecurity.Harden(path);

        var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
        Assert.True(security.AreAccessRulesProtected);
        Assert.NotEmpty(security.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)));

        var probe = Path.Combine(path, "probe.txt");
        File.WriteAllText(probe, "ok");
        Assert.Equal("ok", File.ReadAllText(probe));
    }

    [Fact]
    public void Harden_IsIdempotent()
    {
        var path = Path.Combine(_directory, "user");
        Directory.CreateDirectory(path);

        UserDirectorySecurity.Harden(path);
        var first = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)).Count;

        UserDirectorySecurity.Harden(path);
        var second = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)).Count;

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Harden_IgnoresAnEmptyPath(string value)
    {
        UserDirectorySecurity.Harden(value);
    }

    [Fact]
    public void Harden_IgnoresAMissingDirectory()
    {
        UserDirectorySecurity.Harden(Path.Combine(_directory, "missing"));
        UserDirectorySecurity.Harden(Path.Combine(_directory, "missing", "deeper"));
    }
}
