using System;
using System.IO;
using System.Linq;
using FunSro.Core.Components;
using Xunit;

namespace FunSro.Tests;

public class LanguageResourceLayoutTests
{
    private static readonly string[] Groups =
    {
        "FunSro", "FunSro.Alchemy", "FunSro.Chat", "FunSro.CommandCenter", "FunSro.Default",
        "FunSro.General", "FunSro.Inventory", "FunSro.Items", "FunSro.Log", "FunSro.Lure",
        "FunSro.Map", "FunSro.Party", "FunSro.Protection", "FunSro.Quest", "FunSro.ServerInfo",
        "FunSro.Skills", "FunSro.Statistics", "FunSro.Trade", "FunSro.Training",
    };

    private sealed class Layout : IDisposable
    {
        public string Root { get; }
        public string Languages => Path.Combine(Root, "Data", "Languages");

        public Layout()
        {
            Root = Path.Combine(Path.GetTempPath(), "funsro-layout-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Languages);
        }

        public Layout WriteList(params string[] lines)
        {
            File.WriteAllLines(Path.Combine(Languages, "langs.rsl"), lines);
            return this;
        }

        public Layout WritePack(string group, string language, string content = "Main.Label=Label")
        {
            var directory = Path.Combine(Languages, group);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, language + ".rsl"), content);
            return this;
        }

        public Layout WriteAllGroups()
        {
            foreach (var group in Groups) WritePack(group, "en_US");
            return this;
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch { }
        }
    }

    [Fact]
    public void CompleteLayout_HasNoProblems()
    {
        using var layout = new Layout().WriteList("en_US:English", "de_DE:Deutsch").WriteAllGroups();
        layout.WritePack("FunSro", "de_DE", "Main.Label=Etikett");

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Empty(problems);
    }

    [Fact]
    public void MissingLanguageList_IsReported()
    {
        using var layout = new Layout().WriteAllGroups();

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("Missing language list file", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyLanguageList_IsReported()
    {
        using var layout = new Layout().WriteList().WriteAllGroups();

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("Language list is empty", StringComparison.Ordinal));
    }

    [Fact]
    public void LanguageListWithoutEnglishFallback_IsReported()
    {
        using var layout = new Layout().WriteList("de_DE:Deutsch").WriteAllGroups();

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("en_US fallback", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("english")]
    [InlineData("en:English")]
    [InlineData("en_US")]
    public void MalformedLanguageLine_IsReported(string line)
    {
        using var layout = new Layout().WriteList(line).WriteAllGroups();

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.NotEmpty(problems);
    }

    [Fact]
    public void DuplicateLanguageCode_IsReported()
    {
        using var layout = new Layout().WriteList("en_US:English", "en_US:Other").WriteAllGroups();

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("duplicate language code", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingPackDirectory_IsReportedWithItsPath()
    {
        using var layout = new Layout().WriteList("en_US:English").WriteAllGroups();
        Directory.Delete(Path.Combine(layout.Languages, "FunSro.Trade"), true);

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("FunSro.Trade", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyEnglishFallback_IsReported()
    {
        using var layout = new Layout().WriteList("en_US:English").WriteAllGroups();
        File.WriteAllText(Path.Combine(layout.Languages, "FunSro.Party", "en_US.rsl"), string.Empty);

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("empty en_US fallback", StringComparison.Ordinal));
    }

    [Fact]
    public void UndeclaredPack_IsReported()
    {
        using var layout = new Layout().WriteList("en_US:English").WriteAllGroups();
        layout.WritePack("FunSro", "fr_FR", "Main.Label=Etiquette");

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("not declared", StringComparison.Ordinal));
    }

    [Fact]
    public void PackWithoutEntries_IsReported()
    {
        using var layout = new Layout().WriteList("en_US:English").WriteAllGroups();
        File.WriteAllText(Path.Combine(layout.Languages, "FunSro.Map", "en_US.rsl"), "# only a comment");

        var problems = LanguageManager.ValidateResourceLayout(layout.Root);

        Assert.Contains(problems, p => p.Contains("no key=value entries", StringComparison.Ordinal));
    }

    [Fact]
    public void OriginalTextIsNeverReplacedByAPlaceholder()
    {
        using var layout = new Layout().WriteList("en_US:English").WriteAllGroups();
        var pack = Path.Combine(layout.Languages, "FunSro.Default", "en_US.rsl");
        File.WriteAllText(pack, "Legacy.Key=\"Original English text\"");

        var values = LanguageManager.ParseLanguageFile(pack);

        Assert.Equal("Original English text", values["Legacy.Key"]);
        Assert.DoesNotContain(values.Values, v => v.StartsWith("[", StringComparison.Ordinal) && v.EndsWith("]", StringComparison.Ordinal));
    }
}
