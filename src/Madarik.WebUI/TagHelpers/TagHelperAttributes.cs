using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

public static class TagHelperAttributes
{
    /// <summary>The attribute as it will be written to the page (HTML-encoded), whatever form Razor gave it; null when absent.</summary>
    public static string? Html(ReadOnlyTagHelperAttributeList attributes, string name)
    {
        if (!attributes.TryGetAttribute(name, out var attribute))
            return null;

        switch (attribute.Value)
        {
            case null:
                return string.Empty;
            case string text:
                return HtmlEncoder.Default.Encode(text);
            case IHtmlContent html:
                using (var writer = new StringWriter())
                {
                    html.WriteTo(writer, HtmlEncoder.Default);
                    return writer.ToString();
                }
            default:
                return HtmlEncoder.Default.Encode(attribute.Value.ToString() ?? string.Empty);
        }
    }
}
