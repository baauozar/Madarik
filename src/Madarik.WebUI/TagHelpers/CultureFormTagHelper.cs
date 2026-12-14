using System.Text.Encodings.Web;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// The English canonical address is ?culture=en (SeoLinks) and a visitor who lands there has no language cookie, so a form
/// on that page would post without any language and the reply (validation errors, the sign-up pause message) would come
/// back in Arabic, the default. On a page whose language came from the URL, every form hands it on:
/// a POST form gets ?culture= on its own-site action (a form without an action already posts to the current URL), and a
/// GET form, whose fields replace the action's query, gets a hidden culture field.
/// Nothing changes on pages whose language came from the cookie or the Arabic default, and culture is one of the output cache's
/// query keys, so a stored page never shows another visitor's language in its forms.
/// </summary>
[HtmlTargetElement("form")]
public sealed class CultureFormTagHelper : TagHelper
{
    // After FormTagHelper (-1000), which writes the action from asp-action/asp-controller.
    public override int Order => 1000;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (QueryCulture.Of(ViewContext.HttpContext) is not { } culture)
            return;

        var method = TagHelperAttributes.Html(output.Attributes, "method") ?? TagHelperAttributes.Html(context.AllAttributes, "method");
        if (method is null || string.Equals(method.Trim(), "get", StringComparison.OrdinalIgnoreCase))
        {
            output.PostContent.AppendHtml(
                $"<input type=\"hidden\" name=\"{QueryCulture.Key}\" value=\"{HtmlEncoder.Default.Encode(culture)}\" />");
            return;
        }

        if (TagHelperAttributes.Html(output.Attributes, "action") is { } action && QueryCulture.AddTo(action, culture) is { } updated)
            output.Attributes.SetAttribute("action", new HtmlString(updated));
    }
}
