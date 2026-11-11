using System;
using System.IO;
using FunSro.Core;
using FunSro.Core.Update;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Covers the automatic migration of files and environments written by the pre-rename builds.
/// </summary>
public class ConfigMigrationTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "funsro-config-tests", Guid.NewGuid().ToString("N"));

    public ConfigMigrationTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string Write(string name, params string[] lines)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public void LegacyKeys_AreReadUnderTheNewPrefix()
    {
        var path = Write("profile.rs", "TNBot.Language{en_US}", "TNBot.General.StartBot{True}");

        var config = new Config(path);

        Assert.Equal("en_US", config.Get<string>("FunSro.Language"));
        Assert.True(config.Get("FunSro.General.StartBot", false));
    }

    [Fact]
    public void LegacyFile_IsRewrittenAndBackedUp()
    {
        var path = Write("profile.rs", "TNBot.Language{en_US}", "TNBot.GatewayIndex{2}");

        _ = new Config(path);

        var lines = File.ReadAllLines(path);
        Assert.Contains("FunSro.GatewayIndex{2}", lines);
        Assert.Contains("FunSro.Language{en_US}", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("TNBot.", StringComparison.Ordinal));
        Assert.True(File.Exists(path + ".legacy-backup"));
    }

    [Fact]
    public void ExplicitNewKey_WinsOverLegacyDuplicate()
    {
        var path = Write("profile.rs", "TNBot.Language{de_DE}", "FunSro.Language{en_US}");

        var config = new Config(path);

        Assert.Equal("en_US", config.Get<string>("FunSro.Language"));
        Assert.DoesNotContain(File.ReadAllLines(path), line => line.StartsWith("TNBot.", StringComparison.Ordinal));
    }

    [Fact]
    public void BotNameValue_IsRenamed()
    {
        var path = Write("profile.rs", "TNBot.BotName{TNBot.Training}");

        var config = new Config(path);

        Assert.Equal("FunSro.Training", config.Get<string>("FunSro.BotName"));
    }

    [Fact]
    public void DisabledPluginList_IsRenamed()
    {
        var path = Write("profile.rs", "FunSro.DisabledPlugins{TNBot.Chat,TNBot.Map}");

        var config = new Config(path);

        Assert.Equal("FunSro.Chat,FunSro.Map", config.Get<string>("FunSro.DisabledPlugins"));
    }

    [Fact]
    public void CurrentFile_IsNotRewritten()
    {
        var path = Write("profile.rs", "FunSro.Language{en_US}");
        var original = File.ReadAllText(path);

        var config = new Config(path);

        Assert.Equal("en_US", config.Get<string>("FunSro.Language"));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.False(File.Exists(path + ".legacy-backup"));
    }

    [Fact]
    public void UpdateEnvironment_ReadsLegacyModeVariable()
    {
        var previousPrimary = Environment.GetEnvironmentVariable(UpdateEnvironment.ModeVariable);
        var previousLegacy = Environment.GetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable);

        Environment.SetEnvironmentVariable(UpdateEnvironment.ModeVariable, null);
        Environment.SetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable, "single");

        try
        {
            Assert.Equal("single", UpdateEnvironment.ResolveMode(Path.Combine(_directory, "missing")));
        }
        finally
        {
            Environment.SetEnvironmentVariable(UpdateEnvironment.ModeVariable, previousPrimary);
            Environment.SetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable, previousLegacy);
        }
    }

    [Fact]
    public void UpdateEnvironment_PrimaryModeVariable_WinsOverLegacy()
    {
        var previousPrimary = Environment.GetEnvironmentVariable(UpdateEnvironment.ModeVariable);
        var previousLegacy = Environment.GetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable);

        Environment.SetEnvironmentVariable(UpdateEnvironment.ModeVariable, "portable");
        Environment.SetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable, "single");

        try
        {
            Assert.Equal("portable", UpdateEnvironment.ResolveMode(Path.Combine(_directory, "missing")));
        }
        finally
        {
            Environment.SetEnvironmentVariable(UpdateEnvironment.ModeVariable, previousPrimary);
            Environment.SetEnvironmentVariable(UpdateEnvironment.LegacyModeVariable, previousLegacy);
        }
    }
}
