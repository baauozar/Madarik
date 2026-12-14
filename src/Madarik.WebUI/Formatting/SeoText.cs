using System.Globalization;

namespace Madarik.WebUI.Formatting;

/// <summary>Length rules for what search results show: the title (about 60 characters) and the meta description (155).</summary>
public static class SeoText
{
    public const int TitleLimit = 60;
    public const int DescriptionLimit = 155;

    /// <summary>
    /// "Page | Brand"; a page title that already fills the limit goes without the brand suffix, and one longer than the
    /// limit (a 100-character instructor name) is cut at a word boundary.
    /// </summary>
    public static string Title(string pageTitle, string siteName)
    {
        var full = $"{pageTitle} | {siteName}";
        return full.Length <= TitleLimit ? full : Cut(pageTitle, TitleLimit);
    }

    /// <summary>The description cut at a word boundary, with an ellipsis, so it is never longer than the limit.</summary>
    public static string Description(string description) => Cut(description, DescriptionLimit);

    /// <summary>The text cut at a word boundary with an ellipsis, never splitting a surrogate pair or a letter and its mark.</summary>
    public static string Cut(string value, int limit)
    {
        var text = value.Trim();
        if (text.Length <= limit) return text;

        var end = limit - 1;
        // A combining mark (an Arabic haraka, an accent) stays with its letter: both go rather than a bare letter or mark.
        while (end > 0 && CharUnicodeInfo.GetUnicodeCategory(text[end]) == UnicodeCategory.NonSpacingMark)
            end--;
        // Half of a surrogate pair (an emoji) would be an invalid character.
        if (end > 0 && char.IsHighSurrogate(text[end - 1]))
            end--;

        var cut = text[..end];
        var space = cut.LastIndexOf(' ');
        if (space > limit / 2) cut = cut[..space];
        return cut.TrimEnd(' ', ',', ';', ':', '.', '-', '،', '؛') + "…";
    }
}
