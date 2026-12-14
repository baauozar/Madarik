namespace Madarik.Domain.Common;

public static class BilingualSlugGenerator
{
    public static string GenerateSlug(ReadOnlySpan<char> input)
    {
        if (input.IsEmpty || input.IsWhiteSpace())
            return string.Empty;

        Span<char> buffer = input.Length <= 256
            ? stackalloc char[input.Length]
            : new char[input.Length];

        int writeIndex = 0;
        bool prevDash = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = char.ToLowerInvariant(input[i]);

            // Allow English a-z, digits 0-9, and Arabic letters (\u0621 to \u064A)
            bool isAllowedChar =
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                (c >= '\u0621' && c <= '\u064A');

            if (isAllowedChar)
            {
                buffer[writeIndex++] = c;
                prevDash = false;
            }
            else if ((char.IsWhiteSpace(c) || c == '-' || c == '_') && !prevDash && writeIndex > 0)
            {
                buffer[writeIndex++] = '-';
                prevDash = true;
            }
        }

        if (writeIndex > 0 && buffer[writeIndex - 1] == '-')
        {
            writeIndex--;
        }

        return new string(buffer.Slice(0, writeIndex));
    }
}
