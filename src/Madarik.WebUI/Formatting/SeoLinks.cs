namespace Madarik.WebUI.Formatting;

/// <summary>The page path in English and in Arabic (the Arabic course path uses SlugAr). Normalized and encoded.</summary>
public sealed record SeoPaths(string English, string Arabic);

/// <summary>Where a course page request moves (a 301): the canonical path, and whether ?culture=en is added to the query.</summary>
public sealed record CourseRedirect(string Path, bool AddEnglishQuery);

/// <summary>The page's absolute links: canonical for the display language, the hreflang pair, x-default, and og:locale and its alternate.</summary>
public sealed record SeoLinkSet(
    string Canonical,
    string English,
    string Arabic,
    string XDefault,
    string OgLocale,
    string OgLocaleAlternate);

/// <summary>
/// The only source for canonical, hreflang and og:url links (Views/Shared/_Layout.cshtml) and the sitemap links.
/// The project owner's decision: Arabic is the default language, so the Arabic page is canonical to its bare address and
/// the English page to its address with ?culture=en; x-default is the Arabic page. ?culture=ar still answers (Arabic) but
/// its canonical is the bare address.
/// The origin comes from App:PublicBaseUrl, not from the Host header (which the client controls), and the path is lowercase and encoded, never copied from the request as is.
/// </summary>
public static class SeoLinks
{
    public const string EnglishQuery = "?culture=en";

    public static string BaseUrl(string publicBaseUrl) => publicBaseUrl.TrimEnd('/');

    /// <summary>Lowercase, no trailing /, and everything not allowed in a path is encoded. Empty = "/".</summary>
    public static string NormalizePath(string? path)
    {
        var lower = (path ?? string.Empty).Trim().ToLowerInvariant().TrimEnd('/');
        if (lower.Length == 0)
            return "/";

        // "//host" is read as a link to another site: leading repeated slashes become one.
        lower = "/" + lower.TrimStart('/');
        return new PathString(lower).ToUriComponent();
    }

    public static SeoPaths ForPath(string? path)
    {
        var normalized = NormalizePath(path);
        return new SeoPaths(normalized, normalized);
    }

    /// <summary>A course page: English /courses/{Slug}, Arabic /courses/{SlugAr} (or Slug if it has no Arabic name).</summary>
    public static SeoPaths ForCourse(string slug, string? slugAr)
        => new(
            NormalizePath($"/courses/{slug}"),
            NormalizePath($"/courses/{(string.IsNullOrWhiteSpace(slugAr) ? slug : slugAr.Trim())}"));

    /// <summary>
    /// The course page link in the page's own language, its canonical, and the only place that picks a course address: an
    /// Arabic page links to /courses/{SlugAr} (the English slug there answers 301), an English page to /courses/{Slug}
    /// (CultureLinkTagHelper adds ?culture=en when the URL chose the language).
    /// </summary>
    public static string CoursePath(string slug, string? slugAr)
    {
        var paths = ForCourse(slug, slugAr);
        return CultureFormatter.IsRtl ? paths.Arabic : paths.English;
    }

    /// <summary>
    /// null when the request is on the canonical address of the course page, otherwise where a 301 goes: the path, and
    /// whether ?culture=en must be added to the query (the English address of a course that has an Arabic slug).
    /// The database lookup is tolerant (spaces at both ends, letter case, and the SQL collation ignores a trailing space, U+00AD and tatweel), so every
    /// variant was a 200 page with a new cache key. A request that contains an Arabic letter goes to the Arabic link.
    /// <paramref name="queryCulture"/> is the language the URL asked for (?culture=, <c>QueryCulture.Of</c>): the English
    /// link with ?culture=ar served Arabic content under a canonical pointing elsewhere, so it moves to the Arabic link, and
    /// the Arabic link with ?culture=en to the English one. The bare English link on an Arabic page (no ?culture=, no
    /// English cookie) moves to its English address with ?culture=en; with the English cookie it is the English page.
    /// </summary>
    public static CourseRedirect? CourseRedirectPath(string requestedSlug, string slug, string? slugAr, string? queryCulture, bool isArabicPage)
    {
        var paths = ForCourse(slug, slugAr);
        var requested = Encoded($"/courses/{requestedSlug}");
        var hasArabicSlug = paths.English != paths.Arabic;
        if (hasArabicSlug)
        {
            if (requested == paths.English && queryCulture == "ar")
                return new(paths.Arabic, AddEnglishQuery: false);
            if (requested == paths.Arabic && queryCulture == "en")
                return new(paths.English, AddEnglishQuery: false);
            if (requested == paths.English && queryCulture is null && isArabicPage)
                return new(paths.English, AddEnglishQuery: true);
        }

        if (requested == paths.English || requested == paths.Arabic)
            return null;

        // One hop: the language the URL asked for wins, then the script of the requested slug. Without ?culture= the
        // English target gets it, whatever the cookie says, so the 301 (which browsers keep) is the same for everyone.
        return queryCulture switch
        {
            "ar" => new(paths.Arabic, AddEnglishQuery: false),
            "en" => new(paths.English, AddEnglishQuery: false),
            _ when hasArabicSlug && ContainsArabic(requestedSlug) => new(paths.Arabic, AddEnglishQuery: false),
            _ => new(paths.English, AddEnglishQuery: hasArabicSlug)
        };
    }

    /// <summary>Like <see cref="CourseRedirectPath"/> for a blog post: null when the request matches the stored slug character for character.</summary>
    public static string? BlogRedirectPath(string requestedSlug, string slug)
    {
        var canonical = NormalizePath($"/blog/{slug}");
        return Encoded($"/blog/{requestedSlug}") == canonical ? null : canonical;
    }

    // The request path as the browser sent it (encoded, untouched), to compare with a normalized one.
    private static string Encoded(string path) => new PathString(path).ToUriComponent();

    private static bool ContainsArabic(string value)
    {
        foreach (var c in value)
        {
            if (c is >= '؀' and <= 'ۿ')
                return true;
        }

        return false;
    }

    public static SeoLinkSet Build(string publicBaseUrl, SeoPaths paths, bool isArabic)
    {
        var baseUrl = BaseUrl(publicBaseUrl);
        var english = baseUrl + paths.English + EnglishQuery;
        var arabic = baseUrl + paths.Arabic;

        return new SeoLinkSet(
            Canonical: isArabic ? arabic : english,
            English: english,
            Arabic: arabic,
            XDefault: arabic,
            OgLocale: isArabic ? "ar_SA" : "en_US",
            OgLocaleAlternate: isArabic ? "en_US" : "ar_SA");
    }
}
