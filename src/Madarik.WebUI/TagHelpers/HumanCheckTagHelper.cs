using Madarik.Infrastructure.HumanCheck;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// The human-check widget's container: <c>&lt;human-check action="register" /&gt;</c> renders
/// <c>&lt;div data-human-check data-sitekey="…" data-action="register" data-theme-source="data-theme-effective"&gt;&lt;/div&gt;</c>,
/// which <c>Scripts/human-check.js</c> turns into Cloudflare's widget; the widget adds the token to the form as
/// <c>cf-turnstile-response</c>. Use the action constants of <see cref="Services.HumanCheckActions"/>. Nothing is rendered
/// when the check is off. The theme follows the page: the script reads <c>data-theme-effective</c> on &lt;html&gt;.
/// </summary>
[HtmlTargetElement("human-check", TagStructure = TagStructure.WithoutEndTag)]
public sealed class HumanCheckTagHelper(IOptions<TurnstileOptions> options) : TagHelper
{
    public const string ThemeSource = "data-theme-effective";

    public string Action { get; set; } = string.Empty;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var settings = options.Value;
        if (!settings.IsOn || string.IsNullOrWhiteSpace(Action))
        {
            output.SuppressOutput();
            return;
        }

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("data-human-check", string.Empty);
        output.Attributes.SetAttribute("data-sitekey", settings.SiteKey);
        output.Attributes.SetAttribute("data-action", Action);
        output.Attributes.SetAttribute("data-theme-source", ThemeSource);
    }
}
