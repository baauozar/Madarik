namespace Madarik.Domain.Common;

/// <summary>
/// The identity rule: Western digits 0-9 everywhere. An Arabic keyboard types "٣" or "۳", which would then show in a course title between Western digits.
/// InputSanitizationPipelineBehavior applies it to every text that comes from a form (except passwords and codes).
/// </summary>
public static class WesternDigits
{
    public static string Normalize(string value)
    {
        if (!value.AsSpan().ContainsAnyInRange('٠', '٩') && !value.AsSpan().ContainsAnyInRange('۰', '۹'))
            return value;

        return string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = c switch
                {
                    >= '٠' and <= '٩' => (char)('0' + (c - '٠')), // Arabic-Indic
                    >= '۰' and <= '۹' => (char)('0' + (c - '۰')), // Extended (Persian/Urdu)
                    _ => c
                };
            }
        });
    }
}
