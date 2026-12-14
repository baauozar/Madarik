using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.Application.Features.Courses.DTOs;
using Microsoft.AspNetCore.WebUtilities;

namespace Madarik.WebUI.Services;

/// <summary>
/// The public OutputCache policies in one place (Program.cs and the tests use <see cref="AddPublicOutputCache"/>),
/// and the query rules the cache accepts: every non-canonical value used to be a new cache key with no limit (filling memory or Redis).
/// </summary>
public static partial class PublicOutputCache
{
    /// <summary>
    /// Visitor pages: 5 minutes, varied by the <see cref="QueryKeys"/> keys, culture and the page language. The language
    /// is a key of its own because a bare URL is Arabic by default and English with the language cookie.
    /// </summary>
    public const string Policy = "Public";

    /// <summary>robots.txt: a full day, with no query key (its content comes from settings only).</summary>
    public const string StaticPolicy = "PublicStatic";

    public const string Tag = "public";
    public const string CultureKey = "culture";

    /// <summary>
    /// The query keys by which the "Public" policy separates public pages.
    /// Any link a cached page builds from the query is limited to them, otherwise every visitor would see the first visitor's query.
    /// </summary>
    public static readonly string[] QueryKeys = ["category", "q", "page", "s", CatalogOptions.SortKey, CatalogOptions.PriceKey];

    private const string NotStoredItem = "Madarik.OutputCache.NotStored";

    public static IServiceCollection AddPublicOutputCache(this IServiceCollection services)
    {
        services.AddOutputCache(o =>
        {
            // /COURSES is redirected to /courses before the cache (LowercaseCachedPathMiddleware), and a case-sensitive key closes what is left:
            // letters like ſ and ı match s and i in routing without conversion, and they used to write their copy over the original page's key.
            o.UseCaseSensitivePaths = true;

            o.AddPolicy(Policy, p => p
                .AddPolicy<AnonymousOnlyOutputCachePolicy>() // A signed-in user never reads or writes the cache
                .AddPolicy<CanonicalQueryOnlyCachePolicy>()  // A search or non-canonical query: no read and no store
                .Expire(TimeSpan.FromMinutes(5))
                .SetVaryByHost(false)                         // Links come from App:PublicBaseUrl, so the Host header does not change the page
                .SetVaryByQuery([.. QueryKeys, CultureKey])
                // Both cultures: numbers and counts format with CurrentCulture, so a hand-made cookie c=ar|uic=en must not
                // store its page under the key of the English page. Normal traffic has the two equal (2 values, as before).
                .VaryByValue(_ => new KeyValuePair<string, string>(
                    "lang", $"{CultureInfo.CurrentCulture.Name}|{CultureInfo.CurrentUICulture.Name}"))
                .Tag(Tag));

            o.AddPolicy(StaticPolicy, p => p
                .Expire(TimeSpan.FromDays(1))
                .SetVaryByHost(false)
                .SetVaryByQuery([]));
        });
        return services;
    }

    /// <summary>
    /// A search request: the presence of the q or s key is enough, even with an empty value or spaces (every different text used to be a new copy in the cache).
    /// </summary>
    public static bool IsSearch(IQueryCollection query) => query.ContainsKey("q") || query.ContainsKey("s");

    /// <summary>
    /// The query in the form the site's own links write only: a key that does not repeat, page a number with no leading zeros (1-9999),
    /// category in the form the site stores, culture either ar or en, and no ui-culture. Anything else reaches the live page and is neither read from the cache nor stored.
    /// </summary>
    public static bool IsCanonicalQuery(IQueryCollection query)
    {
        foreach (var (key, values) in query)
        {
            if (values.Count != 1)
                return false;

            var value = values[0] ?? string.Empty;
            var valid = key.ToLowerInvariant() switch
            {
                "page" => PageRule().IsMatch(value),
                "category" => CategoryRule().IsMatch(value),
                CultureKey => value is "ar" or "en",
                // Only the words the catalogue links write; the default order and "any price" are never written.
                CatalogOptions.SortKey => CatalogOptions.IsSortValue(value),
                CatalogOptions.PriceKey => CatalogOptions.IsPriceValue(value),
                // The site never writes it and the language provider ignores it; kept out of the cache all the same.
                "ui-culture" => false,
                _ => true
            };
            if (!valid)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The paths that read each cache-key query key. The vary list is shared by every page on the policy, so a key a page
    /// ignores (?page=2 on the home page, ?sort=price-asc on /blog) would still make a new copy of the same page under a new key.
    /// A key outside this table (a tracking parameter) is not part of the cache key at all and stays harmless.
    /// </summary>
    private static readonly Dictionary<string, string[]> KeyPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["category"] = ["/courses"],
        [CatalogOptions.SortKey] = ["/courses"],
        [CatalogOptions.PriceKey] = ["/courses"],
        ["page"] = ["/courses", "/blog"],
    };

    /// <summary>Every cache-key query key present is one this path reads (see <see cref="KeyPaths"/>).</summary>
    public static bool UsesOnlyItsOwnKeys(PathString path, IQueryCollection query)
    {
        var value = path.Value ?? string.Empty;
        foreach (var key in query.Keys)
        {
            if (KeyPaths.TryGetValue(key, out var paths) && !paths.Contains(value, StringComparer.Ordinal))
                return false;
        }
        return true;
    }

    /// <summary>
    /// The path in the form the site's own links write only: "/" or non-empty segments of lowercase English letters, digits and the Arabic letters that
    /// BilingualSlugGenerator accepts, and . _ - (robots.txt, sitemap.xml). A trailing space (%20, %09, U+3000), U+00AD, ſ or ı
    /// match the original page in routing or SQL comparison, and every variant was a 200 page with a new key. The page returns 301 to the canonical form
    /// where it can (CoursesController, InstructorsController), and this rule closes what is left.
    /// </summary>
    public static bool IsCanonicalPath(PathString path) => PathRule().IsMatch(path.Value ?? string.Empty);

    /// <summary>
    /// The page calls it when its response is correct but does not deserve a place in the cache (a category that does not exist, a page after the last page):
    /// every random value of this kind returns 200 and used to be stored.
    /// </summary>
    public static void DoNotStore(HttpContext context) => context.Items[NotStoredItem] = true;

    public static bool IsMarkedNotStored(HttpContext context) => context.Items.ContainsKey(NotStoredItem);

    /// <summary>
    /// A catalog page link with the non-empty keys only (page=1 is not written), so the browsing link stays canonical and cacheable.
    /// culture: the page language when it came from the URL (QueryCulture.Of), so the next page stays in that language.
    /// </summary>
    public static string CatalogUrl(string? category, string? q, int page, string? culture = null,
        CatalogSort sort = CatalogSort.Newest, CatalogPrice price = CatalogPrice.Any)
    {
        var parts = new List<KeyValuePair<string, string?>>();
        if (!string.IsNullOrWhiteSpace(category))
            parts.Add(new("category", category));
        if (!string.IsNullOrWhiteSpace(q))
            parts.Add(new("q", q));
        if (CatalogOptions.ToQueryValue(sort) is { } sortValue)
            parts.Add(new(CatalogOptions.SortKey, sortValue));
        if (CatalogOptions.ToQueryValue(price) is { } priceValue)
            parts.Add(new(CatalogOptions.PriceKey, priceValue));
        if (page > 1)
            parts.Add(new("page", page.ToString(CultureInfo.InvariantCulture)));
        if (culture is "ar" or "en")
            parts.Add(new(CultureKey, culture));
        return QueryHelpers.AddQueryString("/courses", parts);
    }

    // \z not $: the $ sign accepts a newline at the end of the value (page=1%0A).
    [GeneratedRegex(@"^[1-9][0-9]{0,3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PageRule();

    // Like what the site stores: lowercase English letters, digits and a dash, and the Arabic letters that BilingualSlugGenerator accepts.
    [GeneratedRegex(@"^[a-z0-9ء-ي-]{1,120}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CategoryRule();

    // No trailing slash (except the root) and no empty segment: /courses/ and //courses would be extra keys for one page.
    [GeneratedRegex(@"^(?:/|(?:/[a-z0-9ء-ي._-]+)+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PathRule();
}
