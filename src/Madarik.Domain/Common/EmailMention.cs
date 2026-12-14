namespace Madarik.Domain.Common;

/// <summary>
/// Whether a text names a given email address as a whole address, ignoring case: "smith@corp.com" is named in
/// "Granted role to smith@corp.com." but not in "jsmith@corp.com" (another local part) or "smith@corp.com.au" (another
/// domain). Account erasure uses it, so one person's erasure never touches rows that name someone else.
/// </summary>
public static class EmailMention
{
    public static bool Contains(string? text, string email)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(email))
            return false;

        var address = email.Trim();
        for (var at = text.IndexOf(address, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(address, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + address.Length;
            if (!ContinuesLocalPart(text, at) && !ContinuesDomain(text, end))
                return true;
        }
        return false;
    }

    /// <summary>A character before the match that an address could start with: the match is the tail of a longer local part.</summary>
    private static bool ContinuesLocalPart(string text, int start)
        => start > 0 && IsLocalPartChar(text[start - 1]);

    /// <summary>
    /// The match goes on as a longer domain: a letter, digit or hyphen right after it, or a dot followed by one ("a.com"
    /// then ".au"). A dot that ends a sentence does not count.
    /// </summary>
    private static bool ContinuesDomain(string text, int end)
    {
        if (end >= text.Length)
            return false;
        var next = text[end];
        if (char.IsLetterOrDigit(next) || next == '-')
            return true;
        return next == '.' && end + 1 < text.Length && (char.IsLetterOrDigit(text[end + 1]) || text[end + 1] == '-');
    }

    /// <summary>
    /// The characters addresses use in practice. The rarer ones RFC 5322 allows ('=', '/', '{'...) are left out: they
    /// are what log text puts right before an address ("Email=sara@x.com").
    /// </summary>
    private static bool IsLocalPartChar(char c)
        => char.IsLetterOrDigit(c) || c is '.' or '_' or '%' or '+' or '-';
}
