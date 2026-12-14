using Madarik.Infrastructure.Security;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>Blog content is rendered with Html.Raw, so the sanitizer is the only line of defence.</summary>
public sealed class HtmlSanitizerTests
{
    private readonly HtmlSanitizerService _sanitizer = new();

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>")]
    [InlineData("<form action=\"/account/login\"><input name=\"password\"><button>Sign in</button></form>")]
    [InlineData("<p style=\"position:fixed;inset:0\">overlay</p>")]
    [InlineData("<svg><use href=\"#x\"/></svg>")]
    public void DangerousMarkup_IsRemoved(string input)
    {
        var output = _sanitizer.Sanitize(input);
        foreach (var banned in new[] { "<script", "onerror", "javascript:", "<form", "<input", "<button", "style=", "<svg", "<img" })
            Assert.DoesNotContain(banned, output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EditorMarkup_IsKept()
    {
        const string html = "<h2>Title</h2><p><strong>Bold</strong> and <em>em</em> <a href=\"https://madarik.example/x\" rel=\"nofollow noopener\" target=\"_blank\">link</a></p><ul><li>one</li></ul><blockquote>q</blockquote><pre><code>var x = 1;</code></pre>";
        var output = _sanitizer.Sanitize(html);
        foreach (var kept in new[] { "<h2>", "<strong>", "<em>", "href=\"https://madarik.example/x\"", "<ul>", "<li>", "<blockquote>", "<pre><code>" })
            Assert.Contains(kept, output);
    }

    [Theory]
    [InlineData("<a href=\"https://evil.example\" rel=\"opener\" target=\"_blank\">x</a>", "noopener noreferrer")]
    [InlineData("<a href=\"https://evil.example\" target=\"_blank\">x</a>", "noopener noreferrer")]
    [InlineData("<a href=\"https://evil.example\" rel=\"nofollow noopener\" target=\"_blank\">x</a>", "nofollow noopener noreferrer")]
    [InlineData("<a href=\"https://evil.example\" rel=\"OPENER nofollow\" target=\"x\">x</a>", "nofollow noopener noreferrer")]
    public void BlogHtml_LinkOpeningANewTab_NeverKeepsOpenerAndKeepsTheAuthorsOtherTokens(string input, string expectedRel)
    {
        var anchor = Anchor(_sanitizer.Sanitize(input));

        Assert.Equal(expectedRel, anchor.GetAttribute("rel"));
    }

    [Fact]
    public void BlogHtml_LinkInTheSameTab_KeepsItsRel()
    {
        Assert.Equal("nofollow", Anchor(_sanitizer.Sanitize("<a href=\"https://a.example\" rel=\"nofollow\">x</a>")).GetAttribute("rel"));
        Assert.False(Anchor(_sanitizer.Sanitize("<a href=\"https://a.example\">x</a>")).HasAttribute("rel"));
    }

    private static AngleSharp.Dom.IElement Anchor(string html)
        => new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html).QuerySelector("a")!;
}
