using System.Globalization;
using FluentValidation;

namespace Madarik.Application.Common.Validators;

/// <summary>
/// Custom validation messages in the UI language. The Application layer does not know resx files, so the UI sets <see cref="Resolver"/> once at startup
/// (it reads SharedResource with the current request culture). Without it (in tests, for example) the fallback English message appears.
/// FluentValidation's built-in messages (NotEmpty, MaximumLength...) are translated automatically by the request culture, and field names come from
/// ValidatorOptions.Global.DisplayNameResolver, which the UI also sets.
/// </summary>
public static class ValidationText
{
    public static Func<string, string?>? Resolver { get; set; }

    public static string Get(string key, string fallback) => Resolver?.Invoke(key) ?? fallback;

    /// <summary>A custom message from resx by the key <paramref name="key"/> (it also becomes the error's ErrorCode).</summary>
    public static IRuleBuilderOptions<T, TProperty> WithText<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, string key, string fallback, params object[] args)
        => rule
            .WithMessage(_ => args.Length == 0
                ? Get(key, fallback)
                : string.Format(CultureInfo.CurrentCulture, Get(key, fallback), args))
            .WithErrorCode(key);
}
