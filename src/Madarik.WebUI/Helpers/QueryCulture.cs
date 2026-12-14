using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Primitives;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The page language when it came from the URL (?culture=en, the English canonical address, or the ?culture=ar override)
/// rather than the cookie or the Arabic default. Such a page has to hand the language on to its forms
/// (CultureFormTagHelper) and links (CultureLinkTagHelper) because nothing else carries it.
/// </summary>
public static partial class QueryCulture
{
    public const string Key = "culture";
    public const string Arabic = "ar";
    public const string English = "en";

    /// <summary>"ar" or "en" (a supported culture, never the raw query text), or null when the URL did not pick it.</summary>
    public static string? Of(HttpContext context) =>
        context.Features.Get<IRequestCultureFeature>() is { Provider: QueryStringRequestCultureProvider } feature
            ? feature.RequestCulture.UICulture.Name
            : null;

    /// <summary>
    /// The query with every culture pair dropped (any letter case, or an encoded key such as cultur%65 once parsed) and
    /// <paramref name="culture"/> added when it is not null. Appending instead turned ?culture=xx into ?culture=xx&amp;culture=en,
    /// still not a language, so the course redirect answered again with a longer query each time.
    /// </summary>
    public static QueryString Replace(IEnumerable<KeyValuePair<string, StringValues>> query, string? culture)
    {
        var builder = new QueryBuilder(query.Where(p => !string.Equals(p.Key, Key, StringComparison.OrdinalIgnoreCase)));
        if (culture is not null)
            builder.Add(Key, culture);
        return builder.ToQueryString();
    }

    /// <summary>
    /// The encoded own-site URL with ?culture= added, or null when it must stay as it is: another site (or a relative or
    /// fragment-only URL), already carrying a culture, or the language switch itself (it sets the language on its own).
    /// </summary>
    public static string? AddTo(string encodedUrl, string culture)
    {
        var url = encodedUrl.Trim();
        if (!url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.StartsWith("/\\", StringComparison.Ordinal) ||
            url.StartsWith("/culture/", StringComparison.OrdinalIgnoreCase) ||
            HasCultureKey().IsMatch(url))
            return null;

        var fragment = FragmentStart(url);
        var (path, hash) = fragment < 0 ? (url, "") : (url[..fragment], url[fragment..]);
        var separator = path.Contains('?') ? "&amp;" : "?";
        return $"{path}{separator}{Key}={HtmlEncoder.Default.Encode(culture)}{hash}";
    }

    /// <summary>
    /// Where the #fragment starts. The URL is HTML-encoded text, so a hash right after an ampersand is a numeric character reference of
    /// an attribute value (an Arabic slug is written as a run of them), not a fragment: cutting there broke the slug and the query.
    /// </summary>
    private static int FragmentStart(string url)
    {
        for (var i = 0; i < url.Length; i++)
            if (url[i] == '#' && (i == 0 || url[i - 1] != '&'))
                return i;
        return -1;
    }

    // culture as a query key (?culture=, &culture= or the encoded &amp;culture=), not as part of another key or value.
    [GeneratedRegex(@"[?&;]culture=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HasCultureKey();
}
