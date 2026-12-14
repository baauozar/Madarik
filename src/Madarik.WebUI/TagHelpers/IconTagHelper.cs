using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// Lucide icon from the sprite: <c>&lt;icon name="book-open" class="ic--sm ic--dir" /&gt;</c> renders
/// <c>&lt;svg class="ic ic--sm ic--dir" aria-hidden="true" focusable="false"&gt;&lt;use href="/img/icons.svg?v=…#book-open"&gt;</c>.
/// The sprite URL carries the same content hash as asp-append-version, so it can be cached as immutable and a new
/// icon is never missing from an old cached copy. Icons are decorative: the control that holds one carries the accessible name.
/// </summary>
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper(IFileVersionProvider fileVersionProvider) : TagHelper
{
    public const string SpritePath = "/img/icons.svg";

    public string Name { get; set; } = string.Empty;

    /// <summary>Extra classes after "ic": ic--sm, ic--dir (mirrors in RTL), ic--fill, ic--back, ic--chev, theme-ic-*.</summary>
    public string? Class { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext? ViewContext { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        // The provider caches the hash per file (and watches it), so this is a dictionary lookup per icon.
        var sprite = fileVersionProvider.AddFileVersionToPath(ViewContext?.HttpContext.Request.PathBase ?? default, SpritePath);

        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(Class) ? "ic" : "ic " + Class.Trim());
        output.Attributes.SetAttribute("aria-hidden", "true");
        output.Attributes.SetAttribute("focusable", "false");
        output.Content.SetHtmlContent($"<use href=\"{HtmlEncoder.Default.Encode(sprite)}#{HtmlEncoder.Default.Encode(Name)}\"></use>");
    }
}
