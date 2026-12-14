using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// The links of a page whose language came from the URL (?culture=en, the English canonical address, or the ?culture=ar
/// override) keep it: a visitor there has no language cookie, so a plain /courses link (header, footer, cards,
/// pagination) would open the Arabic site. A bare Arabic page adds nothing.
/// Every own-site page link gets ?culture=; links to other sites, the language switch (/culture/...), files (a last path
/// segment with a dot: /uploads/x.png, /robots.txt) and download links stay as written. Only &lt;a&gt; is touched, so
/// canonical, hreflang and asset URLs never change. culture is one of the output cache's query keys, so a stored page
/// is only ever served to visitors on the same URL language.
/// </summary>
// Every <a>, not only those written with href: the asp-action ones get their href from AnchorTagHelper.
[HtmlTargetElement("a")]
public sealed class CultureLinkTagHelper : TagHelper
{
    // After AnchorTagHelper (-1000), which writes href from asp-action/asp-controller.
    public override int Order => 1000;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (QueryCulture.Of(ViewContext.HttpContext) is not { } culture || output.Attributes.ContainsName("download"))
            return;

        if (TagHelperAttributes.Html(output.Attributes, "href") is { } href && WithCulture(href, culture) is { } updated)
            output.Attributes.SetAttribute("href", new HtmlString(updated));
    }

    /// <summary>The encoded href with the culture added, or null when it stays as it is.</summary>
    public static string? WithCulture(string encodedHref, string culture) =>
        IsFile(encodedHref) ? null : QueryCulture.AddTo(encodedHref, culture);

    private static bool IsFile(string href)
    {
        var end = href.IndexOfAny(['?', '#']);
        var path = end < 0 ? href : href[..end];
        var lastSegment = path[(path.LastIndexOf('/') + 1)..];
        return lastSegment.Contains('.', StringComparison.Ordinal);
    }
}
