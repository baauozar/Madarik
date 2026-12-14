using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The interface is bilingual: every key in one translation file must be in the other with a non-empty value,
/// and with the same placeholders ({0}, {1:N0}...), otherwise the key name shows to the user or string.Format fails.
/// </summary>
public sealed class ResourceFilesStayInStepTests
{
    private static readonly Regex Placeholder = new(@"\{\d+(?:[,:][^}]*)?\}", RegexOptions.Compiled);

    private static List<(string Key, string Value)> Load(string file) => RepoPaths.LoadResx(file);

    private static SortedSet<string> PlaceholdersOf(string value) =>
        new(Placeholder.Matches(value).Select(m => m.Value), StringComparer.Ordinal);

    [Fact]
    public void ArabicAndEnglish_HaveTheSameKeys()
    {
        var en = Load("SharedResource.en.resx").Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var ar = Load("SharedResource.ar.resx").Select(e => e.Key).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(en.Except(ar).Order());
        Assert.Empty(ar.Except(en).Order());
    }

    [Theory]
    [InlineData("SharedResource.en.resx")]
    [InlineData("SharedResource.ar.resx")]
    public void EachKey_AppearsOnceWithAValue(string file)
    {
        var entries = Load(file);

        Assert.Empty(entries.GroupBy(e => e.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Empty(entries.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key));
    }

    [Fact]
    public void Translations_KeepTheSamePlaceholders()
    {
        var ar = Load("SharedResource.ar.resx")
            .GroupBy(e => e.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

        var mismatched = Load("SharedResource.en.resx")
            .Where(e => ar.ContainsKey(e.Key) && !PlaceholdersOf(e.Value).SetEquals(PlaceholdersOf(ar[e.Key])))
            .Select(e => e.Key)
            .ToList();

        Assert.Empty(mismatched);
    }

    // Text("Key"), L["Key"], TextOr("Key"...), WithText("Key"...): a key written literally in code that does not exist in the translation
    // shows to the user as the key name itself.
    private static readonly Regex UsedKey = new(
        // Keys are all Area_Name: text without an underscore (QuestPDF .Text("Madarik")) or a key built by concatenation
        // ("Status_" + x) is not a literal key.
        @"(?:\bText|\bWithText|\bTextOr)\(\s*""(?<key>[A-Za-z][A-Za-z0-9]*_[A-Za-z0-9_]+)""\s*[,)]|\bL\[\s*""(?<key>[A-Za-z][A-Za-z0-9]*_[A-Za-z0-9_]+)""\s*[,\]]",
        RegexOptions.Compiled);

    [Fact]
    public void EveryKeyUsedInTheCode_ExistsInBothLanguages()
    {
        var en = Load("SharedResource.en.resx").Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var ar = Load("SharedResource.ar.resx").Select(e => e.Key).ToHashSet(StringComparer.Ordinal);

        var used = new[] { "src" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(RepoPaths.Root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => UsedKey.Matches(File.ReadAllText(f)).Select(m => (Key: m.Groups["key"].Value, File: Path.GetFileName(f))))
            .ToList();

        Assert.NotEmpty(used);
        var missing = used.Where(u => !en.Contains(u.Key) || !ar.Contains(u.Key))
            .Select(u => $"{u.Key} ({u.File})")
            .Distinct()
            .Order()
            .ToList();
        Assert.Empty(missing);
    }
}
