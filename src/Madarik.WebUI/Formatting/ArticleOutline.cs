using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Madarik.WebUI.Formatting;

/// <summary>One "On this page" link: the heading's id and its plain text.</summary>
public sealed record ArticleTocEntry(string Id, string Text);

/// <summary>An article body ready to render: the HTML with ids on its h2 headings, the table of contents, and plain text.</summary>
/// <remarks>Never changed after Build, so HybridCache may hand out the same instance (ArticleOutlineCache).</remarks>
[System.ComponentModel.ImmutableObject(true)]
public sealed partial record ArticleOutline(string Html, IReadOnlyList<ArticleTocEntry> Toc, string PlainText)
{
    /// <summary>
    /// Gives every h2 without an id the next id (s1, s2, …) and lists it, working on the parsed DOM, never on the markup
    /// as text: a regex over the HTML also matched "&lt;h2&gt;" written inside an attribute value and rewrote it. Runs at
    /// render time over content already sanitized at save time, so stored posts need no migration. The HTML that comes
    /// out is AngleSharp's own serialisation, so attribute values stay encoded and inside their quotes.
    /// </summary>
    public static ArticleOutline Build(string? sanitizedHtml)
    {
        if (string.IsNullOrWhiteSpace(sanitizedHtml))
            return new ArticleOutline(string.Empty, [], string.Empty);

        var document = new HtmlParser().ParseDocument("<!doctype html><html><body></body></html>");
        var body = document.Body!;
        body.InnerHtml = sanitizedHtml;

        var toc = new List<ArticleTocEntry>();
        foreach (var heading in body.QuerySelectorAll("h2"))
        {
            if (heading.HasAttribute("id"))
                continue;
            var id = $"s{toc.Count + 1}";
            heading.SetAttribute("id", id);
            toc.Add(new ArticleTocEntry(id, Collapse(heading.TextContent)));
        }

        // Text nodes joined by a space, so "<p>a</p><p>b</p>" reads "a b" (the meta description and the share text).
        var plain = Collapse(string.Join(" ", body.Descendants<IText>().Select(t => t.Data)));
        return new ArticleOutline(body.InnerHtml, toc, plain);
    }

    private static string Collapse(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
