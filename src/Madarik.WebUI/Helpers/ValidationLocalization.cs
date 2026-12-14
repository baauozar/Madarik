using FluentValidation;
using Madarik.Application.Common.Validators;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// Makes FluentValidation messages use the UI language: custom messages (WithText) are read from Val_* keys in SharedResource,
/// and field names from Field_* keys. FluentValidation's built-in messages are translated by the request culture automatically (Arabic included).
/// The translator reads CurrentUICulture on every call, so setting it once at startup is enough.
/// </summary>
public static class ValidationLocalization
{
    public static void Configure(IStringLocalizer localizer)
    {
        string? Find(string key)
        {
            var text = localizer[key];
            return text.ResourceNotFound ? null : text.Value;
        }

        ValidationText.Resolver = Find;
        ValidatorOptions.Global.DisplayNameResolver = (_, member, _) =>
        {
            if (member is null)
                return null;
            return Find("Field_" + member.Name)
                   ?? (member.Name.EndsWith("Id", System.StringComparison.Ordinal) ? Find("Field_Identifier") : null);
        };
    }
}
