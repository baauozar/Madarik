namespace Madarik.Application.Common.Security;

/// <summary>
/// The one rule for which of a person's two names a page shows (the dashboard shell, the admin activity and audit
/// tables, the sessions table): the page language first, the other language when that one is empty, else null so the
/// caller can fall back to the email.
/// </summary>
public static class PersonName
{
    public static string? Pick(string? en, string? ar, bool preferArabic)
    {
        var first = (preferArabic ? ar : en)?.Trim();
        var second = (preferArabic ? en : ar)?.Trim();
        return !string.IsNullOrEmpty(first) ? first : !string.IsNullOrEmpty(second) ? second : null;
    }
}
