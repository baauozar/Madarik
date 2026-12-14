using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// An empty state quotes the search term, and a term with no spaces (a pasted URL, a long word) has nowhere to wrap: without
/// overflow-wrap the box widened the page on a phone (audit item 19). The fix was lost once by an unrelated commit, so the
/// rule is pinned here. Checked over every file under Styles, so it keeps counting wherever the CSS is split.
/// </summary>
public sealed class LongSearchTermsWrapInEmptyStatesTests
{
    [Fact]
    public void TheEmptyStateBox_BreaksAWordThatHasNoSpaces()
    {
        var css = string.Join("\n", Directory.EnumerateFiles(RepoPaths.WebUi("Styles"), "*.css", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllText));

        var rules = EmptyBoxRules(css);

        Assert.NotEmpty(rules);
        Assert.All(rules, rule => Assert.Contains("overflow-wrap: anywhere", rule, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(".empty{ color: red }", 1)]
    [InlineData(".empty {\n color: red }", 1)]
    [InlineData(".card,\n.empty { color: red }", 1)]
    [InlineData("@media (width < 40rem) { .empty { color: red } }", 1)]
    [InlineData("@reference \"x\"; .empty { color: red }", 1)]
    [InlineData("/* .empty */ .card { color: red }", 0)]
    [InlineData(".x .empty { color: red }", 0)]
    [InlineData(".empty--compact { color: red }", 0)]
    [InlineData(".empty__title { color: red }", 0)]
    public void TheRuleFinder_CountsOnlyRulesThatNameTheBoxItself(string css, int expected) =>
        Assert.Equal(expected, EmptyBoxRules(css).Count);

    /// <summary>
    /// The bodies of the innermost blocks (inside @media too) whose selector list names the box itself: ".empty{" and
    /// ".a, .empty {" count; a descendant ".x .empty" or a modifier ".empty--compact" does not. The selector list starts after
    /// the last ";", so a statement before the rule (an @import or @reference) does not hide it.
    /// </summary>
    private static List<string> EmptyBoxRules(string css) =>
        Regex.Matches(Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline), @"(?<selectors>[^{}]+)\{(?<body>[^{}]*)\}")
            .Where(m => m.Groups["selectors"].Value.Split(';')[^1].Split(',').Any(s => s.Trim() == ".empty"))
            .Select(m => m.Groups["body"].Value)
            .ToList();
}
