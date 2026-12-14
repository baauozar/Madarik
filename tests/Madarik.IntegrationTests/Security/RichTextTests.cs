using System.Diagnostics;
using System.Globalization;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>RichText renders instructor text (bio, announcements, descriptions) as HTML.</summary>
public sealed class RichTextTests
{
    [Theory]
    [InlineData("[x](/courses)", "href=\"/courses\"")]
    [InlineData("[x](https://madarik.example/a)", "href=\"https://madarik.example/a\"")]
    public void AllowedLinks_AreRendered(string input, string expected)
        => Assert.Contains(expected, RichText.Render(input));

    [Theory]
    [InlineData("[x](//evil.com)")]
    [InlineData("[x](/\\evil.com)")]
    [InlineData("[x](/a\\b)")]
    [InlineData("[x](javascript:alert(1))")]
    public void OffSiteOrScriptLinks_StayPlainText(string input)
        => Assert.DoesNotContain("<a ", RichText.Render(input));

    /// <summary>
    /// "*" is legal in an address, and bold/italic used to run over it: [x](/a**b**) put a real &lt;strong&gt; tag inside
    /// href, which broke the link's markup. The Arabic page checks that the Latin-run isolation stays out of the attribute too.
    /// </summary>
    [Theory]
    [InlineData("[x](/a**b**)", "/a**b**")]
    [InlineData("[x](/a/*b*)", "/a/*b*")]
    [InlineData("[x](https://madarik.example/**z**)", "https://madarik.example/**z**")]
    public void FormattingMarksInsideALinkAddress_NeverChangeTheTag_OnAnArabicPage(string input, string href)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try
        {
            var html = RichText.Render($"راجع {input} الآن");

            Assert.Contains($"<a href=\"{href}\" rel=\"nofollow noopener\" target=\"_blank\">", html);
            Assert.DoesNotContain("<strong>", html);
            Assert.DoesNotContain("<em>", html);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// The renderer sets code spans and link addresses aside behind \u0001n\u0001 and \u0002n\u0002 marks. Typed marks are
    /// dropped first, so text can neither turn into another code span nor pull a link address into the page.
    /// </summary>
    [Theory]
    [InlineData("`y` \u00010\u0001")]
    [InlineData("[x](/safe) \u00020\u0002")]
    [InlineData("[x](/a\u00010\u0001) `y`")]
    [InlineData("`y` [x](/safe) \u0002\u00010\u0001\u0002")]
    public void TypedPlaceholderMarks_CannotForgeACodeSpanOrALink(string input)
    {
        var html = RichText.Render(input);

        Assert.Equal(RichText.Render(input.Replace("\u0001", string.Empty).Replace("\u0002", string.Empty)), html);
        Assert.DoesNotContain('\u0001', html);
        Assert.DoesNotContain('\u0002', html);
        Assert.True(CountOf(html, "<code>") <= 1 && CountOf(html, "/safe") <= 1, html);
    }

    private static int CountOf(string text, string value) => text.Split(value).Length - 1;

    /// <summary>Plain text (cards, meta description) keeps a link's text only, whatever its address holds.</summary>
    [Theory]
    [InlineData("See [x](/a**b**) now", "See x now")]
    [InlineData("See [the course](/courses/c-sharp) now", "See the course now")]
    public void PlainText_KeepsOnlyTheLinkText(string input, string expected)
        => Assert.Equal(expected, RichText.ToPlain(input));

    [Fact]
    public void Headings_FollowTheLevelTheCallerAsksFor()
    {
        Assert.Contains("<h3>Intro</h3>", RichText.Render("# Intro"));
        Assert.Contains("<h4>Part</h4>", RichText.Render("## Part"));
        Assert.Contains("<h2>Intro</h2>", RichText.Render("# Intro", 3));
        Assert.Contains("<h3>Part</h3>", RichText.Render("## Part", 3));
    }

    [Fact]
    public void PathologicalInput_FinishesQuickly()
    {
        var input = string.Concat(Enumerable.Repeat("*a ", 20_000));
        var sw = Stopwatch.StartNew();
        var html = RichText.Render(input);
        sw.Stop();

        Assert.NotEmpty(html);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
    }
}
