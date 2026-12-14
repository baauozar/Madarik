using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// Data annotation messages in the page language, like ValidationLocalization does for FluentValidation:
/// a property without [Display] is named by its Field_&lt;Property&gt; key, and an attribute without ErrorMessage gets a
/// generic Val_* key. AddDataAnnotationsLocalization then reads every ErrorMessage as a SharedResource key, so no English
/// default text ("The X field is required.") reaches an Arabic page.
/// </summary>
public sealed class LocalizedValidationMetadataProvider(IStringLocalizer localizer) : IValidationMetadataProvider, IDisplayMetadataProvider
{
    /// <summary>The generic key for an attribute written without ErrorMessage; null keeps the framework text.</summary>
    public static string? DefaultKeyFor(ValidationAttribute attribute) => attribute switch
    {
        RequiredAttribute => "Val_Required",
        MinLengthAttribute => "Val_MinLength",
        MaxLengthAttribute => "Val_MaxLength",
        StringLengthAttribute { MinimumLength: > 0 } => "Val_LengthRange",
        StringLengthAttribute => "Val_MaxLength",
        EmailAddressAttribute => "Val_Email",
        PhoneAttribute => "Val_Phone",
        UrlAttribute => "Val_Url",
        RangeAttribute => "Val_Range",
        RegularExpressionAttribute => "Val_Regex",
        CompareAttribute => "Val_Compare",
        _ => null
    };

    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        // Runs after DataAnnotationsMetadataProvider, so the implicit [Required] of non-nullable reference properties is in
        // the list too.
        var validators = context.ValidationMetadata.ValidatorMetadata;
        foreach (var attribute in validators.OfType<ValidationAttribute>())
        {
            if (!HasNoMessage(attribute))
                continue;

            if (DefaultKeyFor(attribute) is { } key)
                attribute.ErrorMessage = key;
        }

        // A non-nullable value type has no attribute in that list, so the client validator provider made its own
        // [Required] with the English default ("The X field is required.") for data-val-required. Give it the generic
        // key instead. A bool always binds (an unchecked box posts false), so it is not required at all: a consent box
        // that must be ticked says so with its own message (Register: AcceptTerms).
        var type = context.Key.ModelType;
        if (context.Key.MetadataKind != ModelMetadataKind.Property || !type.IsValueType ||
            Nullable.GetUnderlyingType(type) is not null || validators.OfType<RequiredAttribute>().Any())
            return;

        if (type == typeof(bool))
            context.ValidationMetadata.IsRequired = false;
        else
            validators.Add(new RequiredAttribute { ErrorMessage = "Val_Required" });
    }

    /// <summary>The key the site reads for this attribute: its own ErrorMessage, or the generic key when none was written.</summary>
    public static string? MessageKeyFor(ValidationAttribute attribute) =>
        HasNoMessage(attribute) ? DefaultKeyFor(attribute) : attribute.ErrorMessage;

    private static readonly string? DefaultEmailText = new EmailAddressAttribute().ErrorMessage;
    private static readonly string? DefaultPhoneText = new PhoneAttribute().ErrorMessage;
    private static readonly string? DefaultUrlText = new UrlAttribute().ErrorMessage;

    // [EmailAddress], [Phone] and [Url] report their built-in English text through ErrorMessage when none was written.
    private static bool HasNoMessage(ValidationAttribute attribute) =>
        attribute.ErrorMessageResourceType is null && string.IsNullOrEmpty(attribute.ErrorMessageResourceName) &&
        (string.IsNullOrEmpty(attribute.ErrorMessage) ||
         (attribute is EmailAddressAttribute && attribute.ErrorMessage == DefaultEmailText) ||
         (attribute is PhoneAttribute && attribute.ErrorMessage == DefaultPhoneText) ||
         (attribute is UrlAttribute && attribute.ErrorMessage == DefaultUrlText));

    public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
    {
        if (context.Key.MetadataKind != ModelMetadataKind.Property || context.Key.Name is not { } name ||
            context.DisplayMetadata.DisplayName is not null ||
            context.Attributes.Any(a => a is DisplayAttribute or DisplayNameAttribute))
            return;

        var key = "Field_" + name;
        context.DisplayMetadata.DisplayName = () =>
        {
            var text = localizer[key];
            return text.ResourceNotFound ? name : text.Value;
        };
    }
}

public static class LocalizedValidationExtensions
{
    /// <summary>Data annotation messages and display names from SharedResource (Val_* / Field_* keys).</summary>
    public static IMvcBuilder AddSharedResourceValidationMessages(this IMvcBuilder mvc)
    {
        mvc.AddDataAnnotationsLocalization(o =>
            o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));
        mvc.Services.AddOptions<MvcOptions>().Configure<IStringLocalizerFactory>((o, factory) =>
        {
            var localizer = factory.Create(typeof(SharedResource));
            o.ModelMetadataDetailsProviders.Add(new LocalizedValidationMetadataProvider(localizer));
            UseSharedResourceBindingMessages(o.ModelBindingMessageProvider, localizer);
        });
        return mvc;
    }

    /// <summary>
    /// Model binding messages (a posted value that cannot be read, "The value 'x' is not valid for Price.") and the
    /// client data-val-number text from the Val_Bind_* keys. The accessors run per message, so the localizer reads the
    /// request's UI culture at that moment, not the culture at startup.
    /// </summary>
    public static void UseSharedResourceBindingMessages(DefaultModelBindingMessageProvider messages, IStringLocalizer localizer)
    {
        messages.SetMissingBindRequiredValueAccessor(name => localizer["Val_Bind_MissingBindRequiredValue", name]);
        messages.SetMissingKeyOrValueAccessor(() => localizer["Val_Bind_MissingKeyOrValue"]);
        messages.SetMissingRequestBodyRequiredValueAccessor(() => localizer["Val_Bind_MissingRequestBodyRequiredValue"]);
        messages.SetValueMustNotBeNullAccessor(_ => localizer["Val_Bind_ValueMustNotBeNull"]);
        messages.SetAttemptedValueIsInvalidAccessor((value, name) => localizer["Val_Bind_AttemptedValueIsInvalid", value, name]);
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(value => localizer["Val_Bind_NonPropertyAttemptedValueIsInvalid", value]);
        messages.SetUnknownValueIsInvalidAccessor(name => localizer["Val_Bind_UnknownValueIsInvalid", name]);
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => localizer["Val_Bind_NonPropertyUnknownValueIsInvalid"]);
        messages.SetValueIsInvalidAccessor(value => localizer["Val_Bind_ValueIsInvalid", value]);
        messages.SetValueMustBeANumberAccessor(name => localizer["Val_Bind_ValueMustBeANumber", name]);
        messages.SetNonPropertyValueMustBeANumberAccessor(() => localizer["Val_Bind_NonPropertyValueMustBeANumber"]);
    }
}
