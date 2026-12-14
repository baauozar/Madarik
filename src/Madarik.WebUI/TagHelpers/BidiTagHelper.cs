using Madarik.WebUI.Formatting;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// <c>&lt;h1 bidi&gt;@title&lt;/h1&gt;</c>: the text of the element has its Latin names and numbers isolated on Arabic pages
/// («أساسيات لغة C#» keeps «C#» at the end instead of «#C»). Use it on every element that prints a title or a name that
/// someone typed; <c>BidiTextConventionTests</c> fails on a bare one. English pages are returned unchanged.
/// </summary>
[HtmlTargetElement("*", Attributes = AttributeName)]
public sealed class BidiTagHelper : TagHelper
{
    public const string AttributeName = "bidi";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        output.Attributes.RemoveAll(AttributeName);
        var content = (await output.GetChildContentAsync()).GetContent();
        output.Content.SetHtmlContent(BidiText.IsolateInHtml(content));
    }
}
