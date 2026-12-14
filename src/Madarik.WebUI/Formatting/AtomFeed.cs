using System.Globalization;
using System.Text;
using System.Xml;
using Madarik.Application.Features.Blog.DTOs;

namespace Madarik.WebUI.Formatting;

/// <summary>
/// The journal's Atom 1.0 feed, one per language: /blog/feed (Arabic, the default language) and /blog/feed?culture=en (English). Links are the
/// articles' canonical addresses from <see cref="SeoLinks"/> (App:PublicBaseUrl, never the Host header); text is written
/// by XmlWriter, so titles and excerpts are always escaped.
/// </summary>
public static class AtomFeed
{
    public const string ContentType = "application/atom+xml; charset=utf-8";
    public const string Path = "/blog/feed";

    private const string AtomNamespace = "http://www.w3.org/2005/Atom";

    public static string Build(string baseUrl, bool isArabic, string title, string subtitle,
        IReadOnlyList<BlogPostSummaryDto> posts, DateTime nowUtc)
    {
        var feedLinks = SeoLinks.Build(baseUrl, SeoLinks.ForPath(Path), isArabic);
        var journalLinks = SeoLinks.Build(baseUrl, SeoLinks.ForPath("/blog"), isArabic);
        var updated = posts.Count > 0 ? posts.Max(p => p.PublishedAtUtc) : nowUtc;

        var text = new StringBuilder();
        using (var xml = XmlWriter.Create(new StringWriter(text, CultureInfo.InvariantCulture),
                   new XmlWriterSettings { Encoding = Encoding.UTF8, Indent = false, OmitXmlDeclaration = false }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("feed", AtomNamespace);
            xml.WriteAttributeString("xml", "lang", null, isArabic ? "ar" : "en");
            xml.WriteElementString("id", feedLinks.Canonical);
            xml.WriteElementString("title", title);
            xml.WriteElementString("subtitle", subtitle);
            xml.WriteElementString("updated", Timestamp(updated));
            Link(xml, "self", feedLinks.Canonical, "application/atom+xml");
            Link(xml, "alternate", journalLinks.Canonical, "text/html");

            foreach (var post in posts)
            {
                var url = SeoLinks.Build(baseUrl, SeoLinks.ForPath($"/blog/{post.Slug}"), isArabic).Canonical;
                xml.WriteStartElement("entry");
                xml.WriteElementString("id", url);
                xml.WriteElementString("title", isArabic ? post.TitleAr : post.TitleEn);
                Link(xml, "alternate", url, "text/html");
                xml.WriteElementString("published", Timestamp(post.PublishedAtUtc));
                xml.WriteElementString("updated", Timestamp(post.PublishedAtUtc));
                xml.WriteStartElement("author");
                xml.WriteElementString("name", isArabic && !string.IsNullOrWhiteSpace(post.AuthorNameAr) ? post.AuthorNameAr : post.AuthorName);
                xml.WriteEndElement();
                xml.WriteElementString("summary", isArabic ? post.ExcerptAr : post.ExcerptEn);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        // StringWriter reports UTF-16; the response is UTF-8, so the declaration says so.
        return text.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"", StringComparison.Ordinal);
    }

    private static void Link(XmlWriter xml, string rel, string href, string type)
    {
        xml.WriteStartElement("link");
        xml.WriteAttributeString("rel", rel);
        xml.WriteAttributeString("type", type);
        xml.WriteAttributeString("href", href);
        xml.WriteEndElement();
    }

    private static string Timestamp(DateTime utc)
        => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
