namespace Madarik.Domain.Common;

/// <summary>
/// Bidi embedding, override and isolate controls (U+202A-U+202E, U+2066-U+2069) and the invisible direction marks
/// LRM U+200E, RLM U+200F and ALM U+061C (SEC-17). Text holding one can reverse or move what follows it wherever it is
/// shown (a sentence, a list, an email). The zero-width joiner and non-joiner (U+200D, U+200C), which shape Arabic and
/// Persian letters, are allowed. The one definition for the validators (ContentRules) and the official mail markup.
/// </summary>
public static class DirectionControls
{
    public static bool IsRefused(char c)
        => c is >= (char)0x202A and <= (char)0x202E or >= (char)0x2066 and <= (char)0x2069
            or (char)0x200E or (char)0x200F or (char)0x061C;

    public static bool AnyIn(string? value) => value is not null && value.Any(IsRefused);
}
