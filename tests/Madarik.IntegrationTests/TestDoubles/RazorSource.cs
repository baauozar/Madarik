namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// Helpers for tests that read view source. A long constructor call in a view may be wrapped over several lines,
/// so these read the whole call (balanced parentheses) instead of one line.
/// </summary>
internal static class RazorSource
{
    /// <summary>Every call that starts with <paramref name="prefix"/> (for example "new EmptyStateViewModel("), with its 1-based line.</summary>
    public static IEnumerable<(int Line, string Call)> Calls(string text, string prefix)
    {
        var from = 0;
        while ((from = text.IndexOf(prefix, from, StringComparison.Ordinal)) >= 0)
        {
            var depth = 1;
            var i = from + prefix.Length;
            var quote = '\0';
            for (; i < text.Length && depth > 0; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == '\\')
                        i++;
                    else if (c == quote)
                        quote = '\0';
                }
                else if (c == '"')
                    quote = c;
                else if (c == '(')
                    depth++;
                else if (c == ')')
                    depth--;
            }

            var line = 1 + text.Take(from).Count(ch => ch == '\n');
            yield return (line, text[from..i]);
            from = i;
        }
    }

    /// <summary>
    /// Every opening tag that starts with <paramref name="prefix"/> (for example "&lt;form-field"), up to its closing '&gt;'.
    /// A '&gt;' inside a quoted attribute or inside Razor parentheses (<c>@(a &gt; b)</c>) does not end the tag.
    /// </summary>
    public static IEnumerable<(int Line, string Tag)> Tags(string text, string prefix)
    {
        var from = 0;
        while ((from = text.IndexOf(prefix, from, StringComparison.Ordinal)) >= 0)
        {
            var i = from + prefix.Length;
            var quote = '\0';
            var depth = 0;
            for (; i < text.Length; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == quote && depth == 0)
                        quote = '\0';
                    else if (c == '(')
                        depth++;
                    else if (c == ')')
                        depth--;
                }
                else if (c is '"' or '\'')
                    quote = c;
                else if (c == '>')
                    break;
            }

            var line = 1 + text.Take(from).Count(ch => ch == '\n');
            yield return (line, text[from..Math.Min(i + 1, text.Length)]);
            from = i;
        }
    }
}
