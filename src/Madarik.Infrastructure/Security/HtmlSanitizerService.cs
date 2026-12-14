using AngleSharp.Dom;
using Ganss.Xss;
using Madarik.Application.Common.Interfaces;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// Sanitizes blog HTML (rendered with Html.Raw): only the tags the platform editor produces (Scripts/editor.js). The default HtmlSanitizer list
/// allows form/input/button, style and name, so a fake "sign in again" form could be published inside a post.
/// </summary>
public sealed class HtmlSanitizerService : IHtmlSanitizerService
{
    private static readonly string[] Tags =
        ["p", "br", "strong", "b", "em", "i", "h2", "h3", "h4", "ul", "ol", "li", "blockquote", "code", "pre", "a", "hr"];

    private static readonly string[] Attributes = ["href", "rel", "target", "title"];

    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\f', '\r'];

    private readonly HtmlSanitizer _sanitizer;

    public HtmlSanitizerService()
    {
        _sanitizer = new HtmlSanitizer();

        _sanitizer.AllowedTags.Clear();
        foreach (var tag in Tags) _sanitizer.AllowedTags.Add(tag);

        _sanitizer.AllowedAttributes.Clear();
        foreach (var attribute in Attributes) _sanitizer.AllowedAttributes.Add(attribute);

        _sanitizer.AllowedCssProperties.Clear();
        _sanitizer.AllowedAtRules.Clear();

        _sanitizer.AllowedSchemes.Clear();
        _sanitizer.AllowedSchemes.Add("https");
        _sanitizer.AllowedSchemes.Add("mailto");

        // A link that opens another tab must not hand that page window.opener (reverse tabnabbing), whatever rel the author typed;
        // the author's other tokens (nofollow from the editor) stay.
        _sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is IElement { LocalName: "a" } anchor && anchor.HasAttribute("target"))
                anchor.SetAttribute("rel", SafeNewTabRel(anchor.GetAttribute("rel")));
        };
    }

    // rel tokens are ASCII case-insensitive, so they are written lower-case: author tokens first (no opener, no repeats), then noopener and noreferrer.
    private static string SafeNewTabRel(string? rel)
    {
        var tokens = (rel ?? string.Empty)
            .Split(AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.ToLowerInvariant())
            .Where(token => token != "opener")
            .Concat(["noopener", "noreferrer"])
            .Distinct();
        return string.Join(' ', tokens);
    }

    public string Sanitize(string htmlContent)
        => string.IsNullOrWhiteSpace(htmlContent) ? string.Empty : _sanitizer.Sanitize(htmlContent);
}
