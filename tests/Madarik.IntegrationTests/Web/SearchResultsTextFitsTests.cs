using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Search results cut titles near 60 characters and descriptions near 155: a long page title drops the brand suffix,
/// a long description is shortened at a word, and the legal pages are in the sitemap; a page that is not indexed has
/// no canonical.
/// </summary>
public sealed class SearchResultsTextFitsTests
{
    [Fact]
    public void AShortTitle_KeepsTheBrand_ALongOneGoesWithoutIt()
    {
        Assert.Equal("Courses | Madarik", SeoText.Title("Courses", "Madarik"));
        var longTitle = new string('x', 55);
        Assert.Equal(longTitle, SeoText.Title(longTitle, "Madarik"));
    }

    /// <summary>A 100-character instructor name made an 86-character title (the name alone was never cut).</summary>
    [Fact]
    public void ATitleLongerThanTheLimit_IsCutAtAWord()
    {
        var name = string.Join(' ', Enumerable.Repeat("Abdulrahman", 9));   // 107 characters
        var title = SeoText.Title(name, "Madarik");
        Assert.True(title.Length <= SeoText.TitleLimit, $"{title.Length} characters");
        Assert.EndsWith("Abdulrahman…", title, StringComparison.Ordinal);
    }

    [Fact]
    public void ATitleThatIsOneLongWord_IsCutWithAnEllipsis()
    {
        var title = SeoText.Title(new string('x', 120), "Madarik");
        Assert.True(title.Length <= SeoText.TitleLimit, $"{title.Length} characters");
        Assert.EndsWith("…", title, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongArabicName_IsCutAtAWord_WithinTheLimit()
    {
        var name = string.Join(' ', Enumerable.Repeat("عبدالرحمن بن محمد الهاشمي", 4));   // 103 characters
        var title = SeoText.Title(name, "مدارك");
        Assert.True(title.Length <= SeoText.TitleLimit, $"{title.Length} characters");
        Assert.EndsWith("…", title, StringComparison.Ordinal);
        Assert.StartsWith(title[..^1], name, StringComparison.Ordinal);
        Assert.Equal(' ', name[title.Length - 1]);   // the cut fell on a space, not inside a word
    }

    [Fact]
    public void ACut_NeverSplitsAnEmoji()
    {
        var title = SeoText.Title(new string('a', 58) + "\U0001F600" + new string('a', 60), "Madarik");
        Assert.Equal(new string('a', 58) + "…", title);
    }

    /// <summary>The letter sits at index 58 and its combining mark at 59, the cut point: both go.</summary>
    [Theory]
    [InlineData('a', "e\u0301")]        // e + combining acute accent, written as escapes so the source encoding cannot merge them
    [InlineData('\u0628', "\u0628\u064E")]        // Arabic letter + fatha
    public void ACut_NeverLeavesALetterWithoutItsMark(char filler, string letterAndMark)
    {
        var title = SeoText.Title(new string(filler, 58) + letterAndMark + new string(filler, 60), "Madarik");
        Assert.Equal(new string(filler, 58) + "…", title);
    }

    [Fact]
    public void ALongDescription_IsCutAtAWord_WithinTheLimit()
    {
        var words = string.Join(' ', Enumerable.Repeat("كلمة", 60));
        var cut = SeoText.Description(words);
        Assert.True(cut.Length <= SeoText.DescriptionLimit, $"{cut.Length} characters");
        Assert.EndsWith("كلمة…", cut, StringComparison.Ordinal);
        Assert.Equal("Short.", SeoText.Description(" Short. "));
    }

    [Fact]
    public async Task TheSitemap_ListsThePrivacyAndTermsPages()
    {
        await using var site = new TestSite();
        var xml = await site.Visitor().GetStringAsync("/sitemap.xml");
        Assert.Matches("<loc>[^<]*/privacy</loc>", xml);
        Assert.Matches("<loc>[^<]*/terms</loc>", xml);
    }

    [Fact]
    public async Task TheNotFoundPage_HasNoCanonical_AndIsNotIndexed()
    {
        await using var site = new TestSite();
        using var response = await site.Visitor().GetAsync("/no-such-page-here");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("noindex", html, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(html, "<link[^>]*rel=\"canonical\""), "a noindex page carries a canonical link");
    }
}
