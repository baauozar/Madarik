using System.Globalization;
using System.Xml.Linq;

namespace Madarik.WebUI.Formatting;

/// <summary>A page in the sitemap: its two language paths, and the real last modification if known (static pages have no lastmod).</summary>
public sealed record SitemapPage(SeoPaths Paths, DateTime? LastModifiedUtc = null);

/// <summary>
/// Every page in both languages, and each link carries alternate xhtml:link links (en, ar and x-default) as in the page's own hreflang (SeoLinks).
/// The origin comes from App:PublicBaseUrl, not from the Host header. lastmod comes from the content date (course edit, post publish), not from the request time:
/// a date that changes on every visit makes search engines ignore the field.
/// </summary>
public static class SitemapBuilder
{
    private static readonly XNamespace Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";

    public static string Build(string publicBaseUrl, IEnumerable<SitemapPage> pages)
    {
        var sitemap = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(Ns + "urlset",
                new XAttribute(XNamespace.Xmlns + "xhtml", Xhtml),
                pages.SelectMany(page => Entries(publicBaseUrl, page))));

        return sitemap.ToString();
    }

    private static IEnumerable<XElement> Entries(string publicBaseUrl, SitemapPage page)
    {
        // Both language links come from SeoLinks.Build: Arabic is the bare address, English carries ?culture=en.
        var links = SeoLinks.Build(publicBaseUrl, page.Paths, isArabic: true);
        XElement[] alternates =
        [
            Alternate("en", links.English),
            Alternate("ar", links.Arabic),
            Alternate("x-default", links.XDefault)
        ];
        var lastmod = page.LastModifiedUtc is { } modified
            ? new XElement(Ns + "lastmod", modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : null;

        // The Arabic (default language) address first.
        foreach (var loc in new[] { links.Arabic, links.English })
        {
            yield return new XElement(Ns + "url",
                new XElement(Ns + "loc", loc),
                alternates.Select(a => new XElement(a)),
                lastmod is null ? null : new XElement(lastmod),
                new XElement(Ns + "changefreq", "weekly"),
                new XElement(Ns + "priority", "0.8"));
        }
    }

    private static XElement Alternate(string hreflang, string href) => new(Xhtml + "link",
        new XAttribute("rel", "alternate"),
        new XAttribute("hreflang", hreflang),
        new XAttribute("href", href));
}
