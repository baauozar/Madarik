using FluentValidation;
using Madarik.Domain.Entities;

namespace Madarik.Application.Common.Validators;

/// <summary>
/// Shared rules used by validators: non-empty ids, page limits, search lengths.
/// Each validator lives next to the command/query it validates (the same file, or &lt;Command&gt;Validator.cs in the same folder);
/// this folder is for shared rules only (Guards, ContentRules, ValidationText). Data ownership (IDOR) stays inside the handlers.
/// </summary>
internal static class Guards
{
    public const int MaxSearch = 100;
    public const int MaxPage = 100_000;

    public static IRuleBuilderOptions<T, Guid> Id<T>(this IRuleBuilder<T, Guid> rule)
        => rule.NotEqual(Guid.Empty).WithText("Val_Identifier", "A valid identifier is required.");

    public static IRuleBuilderOptions<T, string> UserId<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().MaximumLength(450);

    public static IRuleBuilderOptions<T, string> Slug<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().MaximumLength(200);

    /// <summary>
    /// Category: what the admin types is saved after <see cref="Category.NormalizeSlug"/>, the only form the cache accepts in ?category=.
    /// Text that has no letter or digit left, or is longer than the database column (120), is rejected here.
    /// </summary>
    public static IRuleBuilderOptions<T, string> CategorySlug<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(s => Category.NormalizeSlug(s).Length is > 0 and <= 120)
            .WithText("Val_Slug", "The slug needs English or Arabic letters or digits, up to 120 characters. Spaces become hyphens.");
}
