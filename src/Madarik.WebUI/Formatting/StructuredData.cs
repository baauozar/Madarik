// schema.org data (JSON-LD) for rich Google results: the course, the article, the instructor, and the breadcrumb.
// Serialized with JsonSerializer (which escapes < and > automatically) and passed to the layout through ViewData["JsonLd"].
// baseUrl comes from App:PublicBaseUrl, and pageUrl is the page's canonical from SeoLinks (not the Host header).
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Madarik.WebUI.Formatting;

public static partial class StructuredData
{
    /// <summary>The longest description a JSON-LD node carries.</summary>
    public const int SummaryMaxLength = 300;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>An image suitable for sharing (social networks do not support SVG); otherwise the default image.</summary>
    public static string ShareImage(string baseUrl, string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) || imageUrl.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return $"{baseUrl}/img/og-default.png";
        return imageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? imageUrl : $"{baseUrl}{imageUrl}";
    }

    public static string Course(
        string baseUrl, string pageUrl, string name, string description, decimal price,
        string instructorName, string? imageUrl, decimal averageRating, int reviewsCount, string inLanguage,
        string providerName = "Madarik Academy", string homeName = "Home", string sectionName = "Courses",
        int totalDurationMinutes = 0)
    {
        var instance = Node(("@type", "CourseInstance"), ("courseMode", "Online"));
        if (Workload(totalDurationMinutes) is { } workload)
            instance["courseWorkload"] = workload;

        var course = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Course",
            ["name"] = name,
            ["description"] = PlainSummary(description),
            ["url"] = pageUrl,
            ["image"] = ShareImage(baseUrl, imageUrl),
            ["inLanguage"] = inLanguage,
            ["provider"] = Node(("@type", "EducationalOrganization"), ("name", providerName), ("url", baseUrl), ("sameAs", baseUrl)),
            ["instructor"] = Node(("@type", "Person"), ("name", instructorName)),
            ["offers"] = Node(
                ("@type", "Offer"),
                ("category", price == 0 ? "Free" : "Paid"),
                ("price", price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)),
                ("priceCurrency", "USD"),
                ("availability", "https://schema.org/InStock"),
                ("url", pageUrl)),
            ["hasCourseInstance"] = instance
        };

        // The rating is added only when real reviews exist (Google penalizes made-up ratings)
        if (reviewsCount > 0)
        {
            course["aggregateRating"] = Node(
                ("@type", "AggregateRating"),
                ("ratingValue", averageRating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)),
                ("reviewCount", reviewsCount),
                ("bestRating", 5));
        }

        return JsonSerializer.Serialize(new object[] { course, Breadcrumbs(baseUrl, homeName, (sectionName, $"{baseUrl}/courses"), (name, pageUrl)) }, Options);
    }

    public static string Article(string baseUrl, string pageUrl, string headline, string description, string author, DateTime publishedUtc, string? imageUrl,
        string publisherName = "Madarik Academy", string homeName = "Home", string sectionName = "Journal")
    {
        var article = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Article",
            ["headline"] = headline,
            ["description"] = PlainSummary(description),
            // Rich results refuse SVG: a raster cover, else the default PNG (the same picture as og:image).
            ["image"] = ShareImage(baseUrl, imageUrl),
            ["datePublished"] = publishedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["author"] = Node(("@type", "Person"), ("name", author)),
            ["publisher"] = Node(("@type", "Organization"), ("name", publisherName), ("url", baseUrl), ("logo", Node(("@type", "ImageObject"), ("url", $"{baseUrl}/img/icon-512.png")))),
            ["mainEntityOfPage"] = pageUrl
        };
        return JsonSerializer.Serialize(new object[] { article, Breadcrumbs(baseUrl, homeName, (sectionName, $"{baseUrl}/blog"), (headline, pageUrl)) }, Options);
    }

    public static string Person(string baseUrl, string pageUrl, string name, string jobTitle, string? photoUrl, string organizationName = "Madarik Academy")
    {
        var person = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Person",
            ["name"] = name,
            ["jobTitle"] = jobTitle,
            ["url"] = pageUrl,
            ["worksFor"] = Node(("@type", "EducationalOrganization"), ("name", organizationName))
        };

        // No photo (NULL, drawn as the initial-letter avatar) or an SVG: no image at all, never the site's default
        // picture, which would claim to be this person.
        if (!string.IsNullOrWhiteSpace(photoUrl) && !photoUrl.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            person["image"] = ShareImage(baseUrl, photoUrl);

        return JsonSerializer.Serialize(person, Options);
    }

    /// <summary>
    /// ISO 8601 duration of the course's lessons ("PT6H24M"); null for a course with no timed lesson, so no made-up
    /// workload is published.
    /// </summary>
    public static string? Workload(int totalMinutes)
    {
        if (totalMinutes <= 0)
            return null;
        var (hours, minutes) = (totalMinutes / 60, totalMinutes % 60);
        return "PT" + (hours > 0 ? string.Create(CultureInfo.InvariantCulture, $"{hours}H") : "")
                    + (minutes > 0 ? string.Create(CultureInfo.InvariantCulture, $"{minutes}M") : "");
    }

    /// <summary>
    /// A plain-text summary of a Markdown body for search engines: the opening paragraph (the text before the first
    /// heading) when there is one, with headings, list and quote markers, emphasis, code ticks and link targets removed,
    /// whitespace collapsed, and cut at a word to <see cref="SummaryMaxLength"/> characters. A "#" inside a word (C#) stays.
    /// </summary>
    public static string PlainSummary(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return string.Empty;

        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var firstHeading = Array.FindIndex(lines, l => HeadingLine().IsMatch(l));
        var opening = firstHeading > 0 ? lines[..firstHeading] : lines;
        if (opening.All(string.IsNullOrWhiteSpace))
            opening = lines;

        var text = new StringBuilder();
        foreach (var line in opening)
            text.Append(LineMarker().Replace(line, string.Empty)).Append(' ');

        var plain = Link().Replace(text.ToString(), "$1");
        plain = Emphasis().Replace(plain, string.Empty);
        plain = Whitespace().Replace(plain, " ").Trim();
        if (plain.Length <= SummaryMaxLength)
            return plain;

        var cut = plain.LastIndexOf(' ', SummaryMaxLength - 1);
        return plain[..(cut > 0 ? cut : SummaryMaxLength - 1)].TrimEnd(',', ';', ':', '.', ' ', '،', '؛') + "\u2026";
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s")]
    private static partial Regex HeadingLine();

    // Heading hashes, quote marks, and list bullets or numbers at the start of a line.
    [GeneratedRegex(@"^\s*(?:#{1,6}\s+|>\s?|[-*+]\s+|\d+[.)]\s+)")]
    private static partial Regex LineMarker();

    // [text](url) and ![alt](url) keep their text.
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\*+|`+|(?<![\p{L}\p{N}])_{1,2}|_{1,2}(?![\p{L}\p{N}])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// Builds a JSON-LD node. An anonymous type cannot be used: C# treats "@type" as the identifier "type",
    /// so the keyword would serialize without the "@" and search engines would ignore it.
    /// </summary>
    public static Dictionary<string, object?> Node(params (string Key, object? Value)[] fields)
        => fields.ToDictionary(f => f.Key, f => f.Value);

    /// <summary>The site-wide EducationalOrganization block rendered by the layout.</summary>
    public static string Organization(string name, string baseUrl) => JsonSerializer.Serialize(Node(
        ("@context", "https://schema.org"),
        ("@type", "EducationalOrganization"),
        ("name", name),
        ("url", baseUrl),
        ("logo", $"{baseUrl}/img/icon-512.png")), Options);

    /// <summary>Breadcrumb items carry absolute URLs (the page itself is its canonical URL).</summary>
    private static object Breadcrumbs(string baseUrl, string homeName, params (string Name, string Url)[] items)
    {
        return new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "BreadcrumbList",
            ["itemListElement"] = new[] { (homeName, $"{baseUrl}/") }.Concat(items)
                .Select((it, i) => Node(("@type", "ListItem"), ("position", i + 1), ("name", it.Item1), ("item", it.Item2)))
                .ToArray()
        };
    }
}
