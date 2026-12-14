using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Madarik.WebUI.TagHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Owner decision (audit item 12): Arabic is the default language, the English canonical address is ?culture=en, and a
/// visitor who lands there has no language cookie. Every link on such a page (header, footer, cards, pagination) would
/// drop the culture and open the Arabic site. CultureLinkTagHelper and PublicOutputCache.CatalogUrl carry it (also the
/// ?culture=ar override), while canonical, hreflang, the language switch, asset URLs and pages whose language did not
/// come from the URL (the bare Arabic page) stay as they were.
/// The whole site runs (Program.cs pipeline, environment "Testing", EF InMemory).
/// </summary>
public sealed partial class LinksKeepTheUrlLanguageTests(LinksKeepTheUrlLanguageTests.Site site)
    : IClassFixture<LinksKeepTheUrlLanguageTests.Site>
{
    private const string PublicBaseUrl = "https://madarik.example";
    private static readonly string CultureCookie = EnglishPages.CookieName;

    /// <summary>The Arabic slug of "Course 1" (title «مسار 1»), as the card writes it: lower case and percent-encoded.</summary>
    private static readonly string ArabicCourse1 = new Microsoft.AspNetCore.Http.PathString("/courses/دورة-1").ToUriComponent();

    /// <summary>Ten published courses: one more than a catalogue page, so /courses has a second page.</summary>
    public sealed class Site : TestSite, IAsyncLifetime
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("App:PublicBaseUrl", PublicBaseUrl);

        public async Task InitializeAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Engineering", "هندسة", "engineering");
            var instructor = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, "owner");
            db.AddRange(category, instructor);
            for (var i = 1; i <= 10; i++)
            {
                db.Add(new Course($"Course {i}", $"دورة {i}", $"course-{i}", "A description that is long enough.", "وصف طويل بما يكفي لهذه الدورة.",
                    10m, "/img/courses/course-placeholder-1.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id,
                    false, 0, 60, CourseStatus.Published));
            }
            await db.SaveChangesAsync();
        }

        Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
    }

    [GeneratedRegex("<a\\b[^>]*\\bhref=\"([^\"]*)\"")]
    private static partial Regex AnchorHref();

    private static List<string> LiveSearchHrefs(string json) =>
        [.. System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("courses").EnumerateArray().Select(c => c.GetProperty("href").GetString() ?? string.Empty)];

    private static List<string> Hrefs(string html) => [.. AnchorHref().Matches(html).Select(m => m.Groups[1].Value)];

    private static bool SetsCultureCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith(CultureCookie + "=", StringComparison.Ordinal));

    // An Arabic slug in an href is written as numeric character references (&#x645;): the "#" there is not a fragment.
    [Theory]
    [InlineData("/blog/&#x645;&#x642;&#x627;&#x644;", "/blog/&#x645;&#x642;&#x627;&#x644;?culture=ar")]
    [InlineData("/courses/&#x62F;&#x648;&#x631;&#x629;-1", "/courses/&#x62F;&#x648;&#x631;&#x629;-1?culture=ar")]
    [InlineData("/blog/&#x645;&#x642;&#x627;&#x644;?x=1#top", "/blog/&#x645;&#x642;&#x627;&#x644;?x=1&amp;culture=ar#top")]
    [InlineData("/courses/%D8%AF%D9%88%D8%B1%D8%A9-1", "/courses/%D8%AF%D9%88%D8%B1%D8%A9-1?culture=ar")]
    public void AnArabicSlug_KeepsItsCharacterReferences_WhenTheCultureIsAdded(string href, string expected)
    {
        Assert.Equal(expected, Madarik.WebUI.Helpers.QueryCulture.AddTo(href, "ar"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/courses")]
    [InlineData("/blog")]
    [InlineData("/instructors")]
    [InlineData("/?culture=ar")]
    [InlineData("/courses?culture=ar")]
    public async Task LinksOnArabicPages_NeverCutAnArabicSlugAtItsCharacterReference(string url)
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync(url);

        var broken = Hrefs(html).Where(h => Regex.IsMatch(h, @"&\?|[^&]#x[0-9A-Fa-f]+;")).ToList();
        Assert.Empty(broken);
    }

    [Fact]
    public async Task LinksOnTheEnglishCatalogue_KeepTheCulture()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/courses?culture=en");
        var html = await response.Content.ReadAsStringAsync();
        var hrefs = Hrefs(html);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("lang=\"en\"", html, StringComparison.Ordinal);
        Assert.Contains("/?culture=en", hrefs);                     // logo
        Assert.Contains("/instructors?culture=en", hrefs);          // header and footer navigation
        Assert.Contains("/blog?culture=en", hrefs);
        Assert.Contains("/verify?culture=en", hrefs);               // a literal href, not asp-action
        Assert.Contains("/courses?category=engineering&amp;culture=en", hrefs);
        Assert.Contains("/courses/course-1?culture=en", hrefs);     // course card, English address
        Assert.Contains("#main", hrefs);                            // the skip link stays on the page
        // Every own-site page link carries it; only the language switch sets the language itself.
        var ownPages = hrefs.Where(h => h.StartsWith('/') && !h.StartsWith("/culture/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ownPages);
        Assert.All(ownPages, h => Assert.Matches("[?;]culture=en(#|$)", h));
        Assert.False(SetsCultureCookie(response), "a GET never writes the language cookie for a visitor");
    }

    /// <summary>The ?culture=ar override still answers in Arabic, and its links keep it.</summary>
    [Fact]
    public async Task LinksOnTheArabicOverride_KeepTheCulture()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/courses?culture=ar");
        var html = await response.Content.ReadAsStringAsync();
        var hrefs = Hrefs(html);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("lang=\"ar\"", html, StringComparison.Ordinal);
        Assert.Contains(ArabicCourse1 + "?culture=ar", hrefs);     // course card, Arabic address
        var ownPages = hrefs.Where(h => h.StartsWith('/') && !h.StartsWith("/culture/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ownPages);
        Assert.All(ownPages, h => Assert.Matches("[?;]culture=ar(#|$)", h));
        Assert.False(SetsCultureCookie(response), "a GET never writes the language cookie for a visitor");
    }

    /// <summary>The bare Arabic page: its language did not come from the URL, so no link gets a culture.</summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/courses")]
    [InlineData("/blog")]
    [InlineData("/instructors")]
    public async Task TheBareArabicPage_AddsNoCultureToAnyLink(string path)
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync(path);

        Assert.Contains("lang=\"ar\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Hrefs(html), h => h.StartsWith('/') && !h.StartsWith("/culture/", StringComparison.Ordinal) && h.Contains("culture=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CourseCards_OpenThePageLanguagesAddressWithoutARedirect()
    {
        using var client = site.Visitor();

        var arabicCards = Hrefs(await client.GetStringAsync("/courses")).Where(h => h.StartsWith("/courses/", StringComparison.Ordinal)).ToList();
        var englishCards = Hrefs(await client.GetStringAsync("/courses?culture=en")).Where(h => h.StartsWith("/courses/", StringComparison.Ordinal)).ToList();
        var arabicDetails = await client.GetAsync(ArabicCourse1);
        var englishDetails = await client.GetAsync("/courses/course-1?culture=en");
        var live = await client.GetStringAsync("/courses/live-search");
        var english = await client.GetStringAsync("/courses/live-search?culture=en");

        Assert.NotEmpty(arabicCards);
        Assert.DoesNotContain(arabicCards, h => h.StartsWith("/courses/course-", StringComparison.Ordinal));
        Assert.Contains("/courses/course-1?culture=en", englishCards);
        Assert.Equal(HttpStatusCode.OK, arabicDetails.StatusCode);    // the card link is the canonical page, no 301 hop
        Assert.Equal(HttpStatusCode.OK, englishDetails.StatusCode);
        Assert.Contains(ArabicCourse1, LiveSearchHrefs(live));        // catalog.js cards after a search
        Assert.Contains("/courses/course-1", LiveSearchHrefs(english));
    }

    [Fact]
    public async Task PaginationOnTheEnglishCatalogue_KeepsTheCulture()
    {
        using var client = site.Visitor();

        var first = await client.GetStringAsync("/courses?culture=en");
        var second = await client.GetStringAsync("/courses?page=2&culture=en");

        Assert.Contains("href=\"/courses?page=2&amp;culture=en\" rel=\"next\"", first, StringComparison.Ordinal);
        Assert.Contains("href=\"/courses?culture=en\" rel=\"prev\"", second, StringComparison.Ordinal);
        Assert.Contains("lang=\"en\"", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinksOnPagesWhoseLanguageCameFromTheCookie_AreUnchanged()
    {
        using var client = site.Visitor().InEnglish();

        var html = await client.GetStringAsync("/courses");
        var hrefs = Hrefs(html);

        Assert.Contains("lang=\"en\"", html, StringComparison.Ordinal);
        Assert.Contains("/instructors", hrefs);
        Assert.Contains("/courses/course-1", hrefs);
        Assert.Contains("href=\"/courses?page=2\" rel=\"next\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(hrefs, h => h.StartsWith('/') && !h.StartsWith("/culture/", StringComparison.Ordinal) && h.Contains("culture=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CanonicalHreflangLanguageSwitchAndAssets_AreUnchangedOnTheArabicPage()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/courses");

        Assert.Contains($"<link rel=\"canonical\" href=\"{PublicBaseUrl}/courses\" />", html, StringComparison.Ordinal);
        Assert.Contains($"hreflang=\"en\" href=\"{PublicBaseUrl}/courses?culture=en\"", html, StringComparison.Ordinal);
        Assert.Contains($"hreflang=\"ar\" href=\"{PublicBaseUrl}/courses\"", html, StringComparison.Ordinal);
        Assert.Contains($"hreflang=\"x-default\" href=\"{PublicBaseUrl}/courses\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/culture/setculture?culture=en&amp;returnUrl=%2Fcourses\"", html, StringComparison.Ordinal);
        Assert.Matches("<link rel=\"stylesheet\" href=\"/css/app.css\\?v=[^\"&;]+\"", html);
        Assert.Matches("<script src=\"/js/boot.js\\?v=[^\"&;]+\"", html);
        Assert.Matches("<link rel=\"icon\" href=\"/favicon\\.ico\\?v=[^\"&;]+\"", html);
    }

    [Theory]
    [InlineData("/courses", "/courses?culture=en")]
    [InlineData("/", "/?culture=en")]
    [InlineData("/courses?category=data&amp;page=2", "/courses?category=data&amp;page=2&amp;culture=en")]
    [InlineData("/contact#form", "/contact?culture=en#form")]
    [InlineData("/courses?culture=ar", null)]
    [InlineData("/courses?page=2&amp;culture=en", null)]
    [InlineData("/culture/setculture?culture=en&amp;returnUrl=%2F", null)]
    [InlineData("https://elsewhere.example/page", null)]
    [InlineData("//elsewhere.example/page", null)]
    [InlineData("/\\elsewhere.example/page", null)]
    [InlineData("#main", null)]
    [InlineData("mailto:hello@example.com", null)]
    [InlineData("/uploads/courses/cover.png", null)]
    [InlineData("/robots.txt", null)]
    [InlineData("/sitemap.xml?x=1", null)]
    [InlineData("/courses?agriculture=1", "/courses?agriculture=1&amp;culture=en")]
    public void Links_GetTheCulture_OnlyForThisSitesPages(string href, string? expected)
    {
        Assert.Equal(expected, CultureLinkTagHelper.WithCulture(href, "en"));
    }

    [Theory]
    [InlineData(null, null, 2, "en", "/courses?page=2&culture=en")]
    [InlineData("data", "sql", 1, "en", "/courses?category=data&q=sql&culture=en")]
    [InlineData(null, null, 1, "ar", "/courses?culture=ar")]
    [InlineData(null, null, 2, null, "/courses?page=2")]
    [InlineData(null, null, 2, "fr", "/courses?page=2")]
    public void CatalogueLinks_CarryTheUrlCulture(string? category, string? q, int page, string? culture, string expected)
        => Assert.Equal(expected, PublicOutputCache.CatalogUrl(category, q, page, culture));
}
