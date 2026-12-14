using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Html;

namespace Madarik.WebUI.Formatting;

public static partial class CultureFormatter
{
    public static bool IsRtl => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>
    /// The text in the page language, with Western digits: rows saved before the input sanitizer normalised
    /// digits still hold «دوت نت ١٠», and every bilingual field reaches the page through here.
    /// </summary>
    public static string Pick(string englishValue, string arabicValue)
    {
        var text = Madarik.Domain.Common.WesternDigits.Normalize(IsRtl
            ? (string.IsNullOrWhiteSpace(arabicValue) ? englishValue : arabicValue)
            : (string.IsNullOrWhiteSpace(englishValue) ? arabicValue : englishValue));
        return IsRtl ? AnchorLeadingDots(text) : text;
    }

    // «في .NET 10» showed as «في NET 10.»: a dot between Arabic and a Latin word takes the Arabic direction and jumps to
    // the far side. A left-to-right mark before it (invisible) keeps it on the word, in titles, tables and <title> alike.
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=^|\s)\.(?=[A-Za-z])")]
    private static partial System.Text.RegularExpressions.Regex LeadingDotOfLatinWord();

    private static string AnchorLeadingDots(string text)
        => text.Contains('.') ? LeadingDotOfLatinWord().Replace(text, "‎.") : text;

    /// <summary>
    /// $50 for a whole amount, $49.99 otherwise: N0 rounded 49.99 up to $50 and made a coupon total disagree with the
    /// receipt.
    /// </summary>
    public static string FormatPrice(decimal amount)
        => decimal.Truncate(amount) == amount
            ? string.Create(CultureInfo.InvariantCulture, $"${amount:N0}")
            : string.Create(CultureInfo.InvariantCulture, $"${amount:N2}");

    /// <summary>
    /// A price for a page: <c>&lt;bdi dir="ltr"&gt;$49&lt;/bdi&gt;</c>. A bare «$49» inside Arabic text is drawn «49$»,
    /// so every price in a view goes through here (<c>PricesAreDirectionSafeTests</c>); FormatPrice stays for JSON, JSON-LD and plain text.
    /// </summary>
    public static IHtmlContent PriceHtml(decimal amount)
        => new HtmlString($"<bdi dir=\"ltr\" class=\"price-ltr\">{WebUtility.HtmlEncode(FormatPrice(amount))}</bdi>");

    public static string FormatNumber(int number)
        => number.ToString("N0", CultureInfo.InvariantCulture);

    public static string FormatRating(decimal rating)
        => rating.ToString("0.0", CultureInfo.InvariantCulture);

    public static string FormatDate(DateTime dateUtc)
        => dateUtc.ToString("d MMM yyyy", CultureInfo.CurrentUICulture);

    public static string FormatDateTime(DateTime dateUtc)
        => dateUtc.ToString("d MMM yyyy HH:mm", CultureInfo.CurrentUICulture);

    public static string FormatShortDate(DateOnly day)
        => day.ToString("d MMM", CultureInfo.CurrentUICulture);
}
