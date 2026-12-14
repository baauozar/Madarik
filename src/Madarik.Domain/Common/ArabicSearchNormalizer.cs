using System.Text;

namespace Madarik.Domain.Common;

public static class ArabicSearchNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (char c in input.Trim())
        {
            // Strip Arabic diacritics (Tashkeel) and Tatweel
            if ((c >= '\u064B' && c <= '\u065F') || c == '\u0670' || c == '\u0640')
                continue;

            char normalized = c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ؤ' => 'و',
                'ئ' => 'ي',
                // A no-break space (U+00A0, kept after «و» before a Latin word so "و React" stays on one line) or any
                // other whitespace is a plain space, so a search typed with a normal space still matches.
                _ when char.IsWhiteSpace(c) => ' ',
                _ => char.ToLowerInvariant(c)
            };

            sb.Append(normalized);
        }

        return sb.ToString();
    }

    /// <summary>The stored search text: the normalised fields joined by a space, so that "اساسيات" matches the title "أساسيات".</summary>
    public static string Combine(params string?[] parts)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            var normalized = Normalize(part);
            if (normalized.Length == 0)
                continue;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(normalized);
        }

        return sb.ToString();
    }
}
