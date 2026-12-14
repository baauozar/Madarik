using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using Madarik.WebUI.Models.Components;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// The one form field of the site. It always renders, in this order:
/// label (+ the required asterisk, + an optional link on the same line) → control (+ the show/hide button on a password)
/// → hint → validation message, so every label, control and message sits in the same place on every form.
/// <code>
/// &lt;form-field name="Email" label="@L["Auth_EmailLabel"]" type="email" required maxlength="256" autocomplete="email" /&gt;
/// &lt;form-field asp-for="FullNameEn" label="…" hint="…" /&gt;
/// &lt;form-field type="textarea" name="BioEn" label="…" rows="3" value="@Model.BioEn" /&gt;
/// &lt;form-field type="select" name="CategoryId" label="…" required&gt;&lt;option …&gt;…&lt;/option&gt;&lt;/form-field&gt;
/// &lt;form-field type="checkbox" name="AcceptTerms" value="true"&gt;label text, links allowed&lt;/form-field&gt;
/// &lt;form-field type="file" name="Cover" label="…"&gt;&lt;img … /&gt; (shown above the control)&lt;/form-field&gt;
/// </code>
/// Any attribute it does not know (required, maxlength, min, pattern, autocomplete, inputmode, placeholder, data-*, x-*…) is
/// moved onto the control. Inside a <c>.form__row</c> the field joins the row's subgrid (Styles/components/forms.css), so the
/// controls of one row share a line even when a label wraps or a neighbour has a hint or an error.
/// Scripts/forms.js validates it: <c>[data-field]</c>, <c>[data-error-text]</c>, <c>data-msg-*</c>, <c>[data-reveal-toggle]</c>.
/// </summary>
[HtmlTargetElement("form-field")]
public sealed class FormFieldTagHelper(
    IStringLocalizer<SharedResource> localizer, IFileVersionProvider fileVersionProvider, HtmlEncoder htmlEncoder) : TagHelper
{
    // The site's encoder (the one Razor uses), so Arabic text is written the same way as in the rest of the page.
    private HtmlEncoder Enc => htmlEncoder;

    /// <summary>Optional model binding: gives the name, value, required, maximum length, type and server error.</summary>
    [HtmlAttributeName("asp-for")]
    public ModelExpression? For { get; set; }

    public string? Name { get; set; }
    public string? Label { get; set; }
    public string? Hint { get; set; }

    /// <summary>text (default), email, password, number, url, tel, search, date, datetime-local, file, textarea, select, checkbox.</summary>
    public string? Type { get; set; }

    public string? Value { get; set; }

    /// <summary>A server message to show; otherwise the field's own ModelState error.</summary>
    public string? Error { get; set; }

    /// <summary>The control's id; otherwise {id-prefix}field-{name} (textarea-…, select-… for those kinds).</summary>
    public string? Id { get; set; }

    [HtmlAttributeName("id-prefix")]
    public string? IdPrefix { get; set; }

    public int? Rows { get; set; }

    /// <summary>The options of a select (otherwise the child content). The option chosen before a refused post stays chosen.</summary>
    public IEnumerable<SelectFieldOption>? Options { get; set; }

    /// <summary>A first empty option ("Choose…"), shown when there is more than one option to choose from.</summary>
    [HtmlAttributeName("option-placeholder")]
    public string? OptionPlaceholder { get; set; }

    /// <summary>A link on the label's line (for example "Forgot it?"), on the inline-end side.</summary>
    [HtmlAttributeName("label-link-href")]
    public string? LabelLinkHref { get; set; }

    [HtmlAttributeName("label-link-text")]
    public string? LabelLinkText { get; set; }

    /// <summary>Hide the label visually (it stays for screen readers); the label row keeps its height so the row still lines up.</summary>
    [HtmlAttributeName("label-hidden")]
    public bool LabelHidden { get; set; }

    /// <summary>Extra classes on the wrapper (field--fixed, sm:col-span-2…).</summary>
    [HtmlAttributeName("field-class")]
    public string? FieldClass { get; set; }

    /// <summary>Extra classes on the control after "input" (input--mono, input--otp, input--sm…).</summary>
    [HtmlAttributeName("input-class")]
    public string? InputClass { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var name = Name ?? (For is null ? null : ViewContext.ViewData.TemplateInfo.GetFullHtmlFieldName(For.Name))
            ?? throw new InvalidOperationException("<form-field> needs a name or asp-for.");
        var kind = (Type ?? InferType()).ToLowerInvariant();
        var isTextarea = kind == "textarea";
        var isSelect = kind == "select";
        var isCheckbox = kind == "checkbox";
        var isPassword = kind == "password";

        var idStem = name; // the ids the forms, scripts and e2e tests already use
        var controlId = Id ?? $"{IdPrefix}{(isTextarea ? "textarea" : isSelect ? "select" : "field")}-{idStem}";
        // A field given its own id names its hint and message after it (two forms on a page may share a field name).
        var hintId = Id is null ? $"{IdPrefix}hint-{idStem}" : $"hint-{Id}";
        var errId = Id is null ? $"{IdPrefix}err-{idStem}" : $"err-{Id}";

        var modelState = ViewContext.ViewData.ModelState[name];
        var error = !string.IsNullOrWhiteSpace(Error) ? Error : modelState?.Errors.FirstOrDefault()?.ErrorMessage;
        var hasError = !string.IsNullOrWhiteSpace(error);
        var hasHint = !string.IsNullOrWhiteSpace(Hint);

        // Attributes the helper does not bind go onto the control; they win over the defaults set below.
        var passThrough = output.Attributes.ToList();
        output.Attributes.Clear();
        var required = IsOn(passThrough, "required") ?? (For?.Metadata.ValidatorMetadata.OfType<RequiredAttribute>().Any() ?? false);

        // Attributes in a fixed order (TagBuilder would sort them): id, name, type, value first, as the forms always had them.
        var attrs = new OrderedAttributes();
        attrs.Set("id", controlId);
        // A checkbox reads type, name, value, checked; every other control name, type, value.
        if (isCheckbox)
            attrs.Set("type", kind);
        attrs.Set("name", name);
        if (!isTextarea && !isSelect && !isCheckbox)
            attrs.Set("type", kind);

        var child = (await output.GetChildContentAsync()).GetContent();
        var value = ResolveValue(name, isPassword, modelState);
        var inner = string.Empty;
        if (isTextarea)
        {
            inner = Enc.Encode(value ?? string.Empty);
        }
        else if (isSelect && Options is not null)
        {
            var options = Options.ToList();
            var attempted = modelState?.AttemptedValue;
            var builder = new System.Text.StringBuilder();
            if (OptionPlaceholder is not null && options.Count > 1)
            {
                var nothingChosen = attempted is null ? !options.Any(o => o.Selected) : attempted.Length == 0;
                builder.Append(OptionTag(string.Empty, OptionPlaceholder, nothingChosen));
            }
            foreach (var option in options)
                builder.Append(OptionTag(option.Value, option.Text, attempted is null ? option.Selected : attempted == option.Value));
            inner = builder.ToString();
        }
        else if (isSelect)
        {
            inner = child;
        }
        else if (isCheckbox)
        {
            var boxValue = Value ?? "true";
            attrs.Set("value", boxValue);
            // A checked="…" written on the field decides; otherwise what was posted, otherwise the model.
            if (!passThrough.Any(a => a.Name == "checked"))
            {
                var posted = modelState?.AttemptedValue;
                var isChecked = posted is not null
                    ? posted.Split(',').Contains(boxValue, StringComparer.OrdinalIgnoreCase)
                    : For?.Model is true;
                if (isChecked)
                    attrs.Set("checked", "checked");
            }
        }
        else if (kind != "file")
        {
            attrs.Set("value", value ?? string.Empty);
        }

        if (MaxLengthFromModel() is { } max)
            attrs.Set("maxlength", max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (isTextarea)
            attrs.Set("rows", (Rows ?? 4).ToString(System.Globalization.CultureInfo.InvariantCulture));

        foreach (var attribute in passThrough)
        {
            switch (attribute.Value)
            {
                case bool on when !on:
                    attrs.Remove(attribute.Name);
                    break;
                case bool:
                case null when attribute.ValueStyle == HtmlAttributeValueStyle.Minimized:
                    attrs.Set(attribute.Name, attribute.Name);
                    break;
                case null:
                    break;
                default:
                    attrs.Set(attribute.Name, ValueText(attribute.Value));
                    break;
            }
        }

        // Length floor and "same as" rule: from the model's attributes when asp-for is used, or written on the field (minlength, data-match).
        if (MinLengthFromModel() is { } min and > 0)
            attrs.SetDefault("minlength", min.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // The other field's id is built the way this helper builds ids (flat models): a field with its own id= or a nested prefix needs an explicit data-match.
        if (CompareOtherProperty() is { } other)
            attrs.SetDefault("data-match", $"{IdPrefix}field-{other}");
        if (attrs.Get("minlength") is { } minText && int.TryParse(minText, out var minValue))
            attrs.SetDefault("data-msg-minlength", string.Format(System.Globalization.CultureInfo.CurrentCulture, localizer["Validation_MinLength"].Value, minValue));
        if (attrs.Get("data-match") is not null)
            attrs.SetDefault("data-msg-match", localizer["Val_PasswordsMatch"]);

        if (required)
            attrs.SetDefault("required", "required");
        // Email, phone, link and password text runs left to right even on an Arabic page; a textarea follows its text.
        if (kind is "email" or "tel" or "url" or "password")
            attrs.SetDefault("dir", "ltr");
        // The English or Arabic copy of a bilingual field (TitleEn, BioAr) runs in its own language on either page.
        if (!isCheckbox && !isSelect && LanguageOf(name) is { } fieldDir)
            attrs.SetDefault("dir", fieldDir);
        if (isTextarea)
            attrs.SetDefault("dir", "auto");
        var controlClass = isCheckbox ? InputClass : ("input " + InputClass).Trim();
        if (!string.IsNullOrWhiteSpace(controlClass))
            attrs.SetDefault("class", controlClass.Trim());
        attrs.SetDefault("aria-invalid", hasError ? "true" : "false");
        attrs.SetDefault("aria-describedby", (hasHint ? hintId + " " : "") + errId);
        attrs.SetDefault("data-msg-required", localizer["Validation_Required"]);
        if (!isPassword && !isCheckbox && !isSelect && !isTextarea)
        {
            // forms.js picks the message by the field's type.
            attrs.SetDefault("data-msg-email", localizer["Validation_Email"]);
            attrs.SetDefault("data-msg-url", localizer["Validation_Url"]);
        }

        var tagName = isTextarea ? "textarea" : isSelect ? "select" : "input";
        var control = isTextarea || isSelect
            ? $"<{tagName}{attrs.Render(Enc)}>{inner}</{tagName}>"
            : $"<{tagName}{attrs.Render(Enc)} />";

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", ("field " + (isCheckbox ? "field--check " : "") + FieldClass).Trim());
        output.Attributes.SetAttribute("data-field", null);
        output.Attributes.SetAttribute("data-invalid", hasError ? "true" : "false");
        if (hasError)
            output.Attributes.SetAttribute("data-server", "true");

        var html = output.Content;
        html.Clear();
        var asterisk = required ? "<span class=\"field__req\" aria-hidden=\"true\">*</span>" : string.Empty;

        if (isCheckbox)
        {
            // The box and its sentence are the label; nothing above it, the message below like every other field.
            html.AppendHtml("<label class=\"check check--top field__check\">");
            html.AppendHtml(control);
            html.AppendHtml("<span>");
            html.AppendHtml(string.IsNullOrEmpty(child) ? Enc.Encode(Label ?? string.Empty) : child);
            html.AppendHtml(asterisk);
            html.AppendHtml("</span></label>");
        }
        else
        {
            html.AppendHtml(LabelHidden ? "<div class=\"field__label field__label--hidden\">" : "<div class=\"field__label\">");
            html.AppendHtml($"<label for=\"{Enc.Encode(controlId)}\"{(LabelHidden ? " class=\"sr-only\"" : "")}>{Enc.Encode(Label ?? string.Empty)}{asterisk}</label>");
            if (!string.IsNullOrWhiteSpace(LabelLinkHref) && !string.IsNullOrWhiteSpace(LabelLinkText))
                html.AppendHtml($"<a href=\"{Enc.Encode(LabelLinkHref)}\" class=\"text-link\">{Enc.Encode(LabelLinkText)}</a>");
            html.AppendHtml("</div>");

            html.AppendHtml(isPassword ? "<div class=\"field__control input-wrap\">" : "<div class=\"field__control\">");
            // Child content of a plain field (a cover preview over a file input) goes above the control.
            if (!isTextarea && !isSelect && !string.IsNullOrWhiteSpace(child))
                html.AppendHtml(child);
            html.AppendHtml(control);
            if (isPassword)
            {
                html.AppendHtml(
                    $"<button type=\"button\" class=\"icon-btn\" data-reveal-toggle aria-controls=\"{Enc.Encode(controlId)}\" aria-pressed=\"false\" " +
                    $"aria-label=\"{Enc.Encode(localizer["Auth_ShowPassword"])}\">{Icon("eye", "ic-on")}{Icon("eye-off", "ic-off")}</button>");
            }
            html.AppendHtml("</div>");
        }

        html.AppendHtml("<div class=\"field__below\">");
        if (hasHint)
            html.AppendHtml($"<p class=\"field__hint\" id=\"{Enc.Encode(hintId)}\">{Enc.Encode(Hint!)}</p>");
        html.AppendHtml($"<p class=\"field__error\" id=\"{Enc.Encode(errId)}\">{Icon("circle-alert", "ic--sm")}<span data-error-text>{Enc.Encode(error ?? string.Empty)}</span></p>");
        html.AppendHtml("</div>");
    }

    private string OptionTag(string value, string text, bool selected)
        => $"<option value=\"{Enc.Encode(value)}\"{(selected ? " selected=\"selected\"" : "")}>{Enc.Encode(text)}</option>";

    /// <summary>Attributes kept in the order they were first set; a later Set replaces the value in place.</summary>
    private sealed class OrderedAttributes
    {
        private readonly List<KeyValuePair<string, string>> _items = [];

        public void Set(string name, string value)
        {
            var at = _items.FindIndex(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
                _items[at] = new(name, value);
            else
                _items.Add(new(name, value));
        }

        /// <summary>Only when the field did not set it itself.</summary>
        public void SetDefault(string name, string value)
        {
            if (!_items.Exists(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase)))
                _items.Add(new(name, value));
        }

        public string? Get(string name) => _items.Find(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        public void Remove(string name) => _items.RemoveAll(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase));

        public string Render(HtmlEncoder encoder) => string.Concat(_items.Select(a => $" {a.Key}=\"{encoder.Encode(a.Value)}\""));
    }

    private string InferType()
    {
        if (For is null)
            return "text";
        var metadata = For.Metadata;
        if (metadata.ModelType == typeof(bool))
            return "checkbox";
        return metadata.DataTypeName switch
        {
            nameof(DataType.EmailAddress) => "email",
            nameof(DataType.Password) => "password",
            nameof(DataType.Url) => "url",
            nameof(DataType.PhoneNumber) => "tel",
            nameof(DataType.MultilineText) => "textarea",
            _ => "text",
        };
    }

    private int? MaxLengthFromModel()
        => For?.Metadata.ValidatorMetadata.OfType<StringLengthAttribute>().FirstOrDefault()?.MaximumLength
           ?? For?.Metadata.ValidatorMetadata.OfType<MaxLengthAttribute>().FirstOrDefault()?.Length;

    private int? MinLengthFromModel()
    {
        var metadata = For?.Metadata.ValidatorMetadata;
        return metadata?.OfType<MinLengthAttribute>().FirstOrDefault()?.Length
               ?? metadata?.OfType<StringLengthAttribute>().FirstOrDefault()?.MinimumLength;
    }

    private string? CompareOtherProperty()
        => For?.Metadata.ValidatorMetadata.OfType<CompareAttribute>().FirstOrDefault()?.OtherProperty;

    /// <summary>What to show: the value given, otherwise what was typed before a refused post, otherwise the model. A password never comes back.</summary>
    private string? ResolveValue(string name, bool isPassword, Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateEntry? modelState)
    {
        if (isPassword)
            return null;
        // A value given (even empty) is the value: rows of one list share field names, so another row's typed value must not leak in.
        if (Value is not null)
            return Value;
        if (modelState?.AttemptedValue is { } attempted)
            return attempted;
        return For?.Model switch
        {
            null => null,
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            var model => model.ToString(),
        };
    }

    // Case-sensitive on the suffix, so "Token" or "Calendar" are not read as a language.
    internal static string? LanguageOf(string name)
        => name.EndsWith("En", StringComparison.Ordinal) ? "ltr"
            : name.EndsWith("Ar", StringComparison.Ordinal) ? "rtl"
            : null;

    private static bool? IsOn(List<TagHelperAttribute> attributes, string name)
    {
        var attribute = attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (attribute is null)
            return null;
        return attribute.Value is not false;
    }

    private static string ValueText(object value) => value switch
    {
        Microsoft.AspNetCore.Html.IHtmlContent content => HtmlContentText(content),
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>An attribute written with Razor (<c>placeholder="@L["Key"]"</c>) arrives as HTML content: back to plain text (TagBuilder encodes it again).</summary>
    private static string HtmlContentText(Microsoft.AspNetCore.Html.IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, NullHtmlEncoder.Default);
        return System.Net.WebUtility.HtmlDecode(writer.ToString());
    }

    private string Icon(string name, string extraClass)
    {
        var sprite = fileVersionProvider.AddFileVersionToPath(ViewContext.HttpContext.Request.PathBase, IconTagHelper.SpritePath);
        return $"<svg class=\"ic {extraClass}\" aria-hidden=\"true\" focusable=\"false\"><use href=\"{Enc.Encode(sprite)}#{Enc.Encode(name)}\"></use></svg>";
    }
}
