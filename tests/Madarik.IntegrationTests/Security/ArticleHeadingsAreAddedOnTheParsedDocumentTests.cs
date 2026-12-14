using AngleSharp.Html.Parser;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The article page gave its h2 headings ids with a regex over the stored HTML, and the result went out through
/// Html.Raw: "&lt;h2&gt;" written inside an attribute value matched too. The ids are now set on the parsed document.
/// </summary>
public sealed class ArticleHeadingsAreAddedOnTheParsedDocumentTests
{
    [Fact]
    public void AHeadingWrittenInsideAnAttribute_StaysText_AndAddsNoMarkup()
    {
        const string stored = "<p><a href=\"/x\" title=\"<h2 x>y</h2>\">link</a></p><h2>Real</h2>";

        var outline = ArticleOutline.Build(stored);

        var body = new HtmlParser().ParseDocument($"<!doctype html><body>{outline.Html}</body>").Body!;
        var heading = Assert.Single(body.QuerySelectorAll("h2"));
        Assert.Equal(("s1", "Real"), (heading.Id, heading.TextContent));
        var link = Assert.Single(body.QuerySelectorAll("a"));
        Assert.Equal("<h2 x>y</h2>", link.GetAttribute("title"));
        Assert.Empty(link.Children);
        Assert.Equal([new ArticleTocEntry("s1", "Real")], outline.Toc);
    }

    [Fact]
    public void Headings_GetIdsInOrder_AndTheContentsListTheirText()
    {
        var outline = ArticleOutline.Build(
            "<h2>First &amp; <em>best</em></h2><p>Body</p><h2 id=\"kept\">Own id</h2><h3>Not listed</h3><h2>Second</h2>");

        Assert.Equal([new ArticleTocEntry("s1", "First & best"), new ArticleTocEntry("s2", "Second")], outline.Toc);
        Assert.Contains("<h2 id=\"s1\">First &amp; <em>best</em></h2>", outline.Html, StringComparison.Ordinal);
        Assert.Contains("<h2 id=\"kept\">Own id</h2>", outline.Html, StringComparison.Ordinal);
        Assert.Contains("<h2 id=\"s2\">Second</h2>", outline.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainText_KeepsWordsApartAcrossTags_AndIsDecoded()
        => Assert.Equal("Intro one & two Next",
            ArticleOutline.Build("<h2>Intro</h2><p>one &amp; two</p><p>Next</p>").PlainText);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptyArticle_HasNoContentsAndNoText(string? stored)
    {
        var outline = ArticleOutline.Build(stored);

        Assert.Equal((string.Empty, string.Empty), (outline.Html, outline.PlainText));
        Assert.Empty(outline.Toc);
    }
}
