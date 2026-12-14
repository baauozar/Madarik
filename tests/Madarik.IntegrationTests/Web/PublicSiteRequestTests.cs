using System.Net;
using System.Text;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The whole site (Program.cs pipeline and policies, environment "Testing") with a recording output-cache store, so the
/// middleware order is tested as it runs, not as it is written. The database is EF InMemory and empty.
/// </summary>
public sealed class PublicSiteRequestTests(PublicSiteRequestTests.Site site) : IClassFixture<PublicSiteRequestTests.Site>
{
    private const string PublicBaseUrl = "https://madarik.example";

    public sealed class RecordingStore : IOutputCacheStore
    {
        private readonly Dictionary<string, byte[]> _entries = new();
        private readonly Lock _lock = new();
        private int _writes;

        public int Writes => Volatile.Read(ref _writes);

        public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
        {
            lock (_lock)
                return ValueTask.FromResult(_entries.TryGetValue(key, out var value) ? value : null);
        }

        public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
        {
            lock (_lock)
                _entries[key] = value;
            Interlocked.Increment(ref _writes);
            return ValueTask.CompletedTask;
        }
    }

    public sealed class Site : TestSite
    {
        public RecordingStore Store { get; } = new();

        // App:PublicBaseUrl comes from src/Madarik.WebUI/appsettings.Testing.json (PublicBaseUrl above), like every "Testing" host.
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("RateLimiting:SearchPerMinute", "1000");

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.RemoveAll<IOutputCacheStore>();
            services.AddSingleton<IOutputCacheStore>(Store);
        }

        // Each request is a fresh visitor: a cookie would keep a page out of the output cache.
        protected override bool HandleCookies => false;

        private Task? _course;

        /// <summary>One published course: English slug "canon-data", Arabic slug "دورة-البيانات" (from its Arabic title).</summary>
        public Task SeedCourseAsync() => _course ??= SeedAsync();

        private async Task SeedAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Data", "بيانات", "canon-data-category");
            var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "canon-instructor");
            db.AddRange(category, instructor,
                new Course("Canon Data", "دورة البيانات", "canon-data", "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                    10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published));
            await db.SaveChangesAsync();
        }
    }

    private static HttpRequestMessage Get(string url, HttpContent? body = null) => new(HttpMethod.Get, url) { Content = body };

    [Fact]
    public async Task GetWithAFormBody_Gets400_AndDoesNotChangeTheCachedCatalogue()
    {
        using var client = site.Visitor();
        var first = await client.GetAsync("/courses");
        var cachedPage = await first.Content.ReadAsStringAsync();
        var writes = site.Store.Writes;
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(writes > 0, "the visitor's catalogue page should be stored");

        // MVC binds form fields on GET too; the cache key only sees the path and the query.
        var withForm = await client.SendAsync(Get("/courses", new FormUrlEncodedContent([new("q", "poisoned"), new("category", "x")])));
        var withRawBody = await client.SendAsync(Get("/courses", new ByteArrayContent(Encoding.UTF8.GetBytes("q=poisoned"))));
        var headWithBody = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/courses") { Content = new StringContent("x") });

        Assert.Equal(HttpStatusCode.BadRequest, withForm.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, withRawBody.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, headWithBody.StatusCode);
        Assert.Equal(writes, site.Store.Writes);
        Assert.Equal(cachedPage, await (await client.GetAsync("/courses")).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/privacy?ui-culture=en", "ar")]
    [InlineData("/privacy?culture=ar&ui-culture=en", "ar")]
    [InlineData("/privacy?culture=en&ui-culture=ar", "en")]
    public async Task UiCultureInTheQuery_ChangesNoLanguage_AndIsNeverStored(string url, string lang)
    {
        // ?ui-culture= used to switch the page language while the cache key saw no culture, so the stored page and its
        // ?culture= links reached visitors of another URL.
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"<html lang=\"{lang}\"", html, StringComparison.Ordinal);
        Assert.Equal(writes, site.Store.Writes);
    }

    /// <summary>
    /// Audit item 12: Arabic is the default language. The browser's Accept-Language is not read (it is not part of the
    /// cache key), so a bare URL is the Arabic page for everyone, writes no cookie, and is stored once.
    /// </summary>
    [Fact]
    public async Task ABareUrl_WithAnEnglishBrowser_IsTheArabicPage_WritesNoCookie_AndIsStoredOnce()
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        foreach (var acceptLanguage in new[] { "en-US,en;q=0.9", "en-GB", "ar" })
        {
            using var request = Get("/terms");   // a page no other test here asks for, so the first visit stores it
            request.Headers.Add("Accept-Language", acceptLanguage);
            var response = await client.SendAsync(request);
            var html = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("<html lang=\"ar\" dir=\"rtl\"", html, StringComparison.Ordinal);
            Assert.False(response.Headers.Contains("Set-Cookie"), $"Accept-Language {acceptLanguage} wrote a cookie");
        }

        Assert.Equal(writes + 1, site.Store.Writes);
    }

    /// <summary>The page language: ?culture= on the URL, then the language cookie, then Arabic.</summary>
    [Theory]
    [InlineData("", null, "ar")]
    [InlineData("", "ar", "ar")]
    [InlineData("", "en", "en")]
    [InlineData("?culture=en", null, "en")]
    [InlineData("?culture=en", "ar", "en")]
    [InlineData("?culture=en", "en", "en")]
    [InlineData("?culture=ar", null, "ar")]
    [InlineData("?culture=ar", "ar", "ar")]
    [InlineData("?culture=ar", "en", "ar")]
    public async Task ThePageLanguage_IsTheQuery_ThenTheCookie_ThenArabic(string query, string? cookie, string lang)
    {
        using var client = site.Visitor();
        using var request = Get("/privacy" + query);
        if (cookie is not null)
            request.Headers.Add("Cookie", $"{EnglishPages.CookieName}=c%3D{cookie}%7Cuic%3D{cookie}");

        var html = await (await client.SendAsync(request)).Content.ReadAsStringAsync();

        Assert.Contains($"<html lang=\"{lang}\"", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// Security review of audit item 12 (SEC-01): the key used the UI culture only, so a hand-made cookie c=ar|uic=en
    /// stored a page whose numbers and counts were formatted in Arabic under the key of the English page. Both cultures
    /// are in the key: the English visitor after it gets a page of its own.
    /// </summary>
    [Fact]
    public async Task AMixedCultureCookie_NeverStoresAPageForTheOtherLanguage()
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        foreach (var cookie in new[] { "c%3Dar%7Cuic%3Den", "c%3Den%7Cuic%3Den" })
        {
            using var request = Get("/instructors");   // a page no other test here asks for with a cookie
            request.Headers.Add("Cookie", $"{EnglishPages.CookieName}={cookie}");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(writes + 2, site.Store.Writes);
    }

    [Fact]
    public async Task SearchesAndNonCanonicalQueries_AreNeverStored()
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        string[] queries =
        [
            "?q=", "?q=%20%20", "?q=sql", "?page=0001", "?page=0", "?category=Data", "?culture=fr", "?page=2&page=3",
            "?category=made-up-category",   // well-formed but unknown: a 200 page, never stored
            "?page=7"                       // past the last page
        ];
        foreach (var query in queries)
        {
            var response = await client.GetAsync("/courses" + query);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"/courses{query} returned {response.StatusCode}");
        }
        var blogSearch = await client.GetAsync("/blog?s=");

        Assert.Equal(HttpStatusCode.OK, blogSearch.StatusCode);
        Assert.Equal(writes, site.Store.Writes);

        // The canonical form still is.
        await client.GetAsync("/courses?culture=ar&page=1");
        Assert.Equal(writes + 1, site.Store.Writes);
    }

    [Fact]
    public async Task Head_IsServedOnPublicPages_AndRefusedWhereAGetChangesState()
    {
        using var client = site.Visitor();

        var catalogue = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/about-us"));
        var home = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/"));
        var live = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/health/live"));
        var confirm = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/account/confirm-email?userId=someone&code=abc"));
        var deleted = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/account/deleted"));

        Assert.Equal(HttpStatusCode.OK, catalogue.StatusCode);
        Assert.Empty(await catalogue.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleted.StatusCode);
        Assert.Contains("GET", confirm.Content.Headers.Allow);

        // GET still works there.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/account/confirm-email?userId=someone&code=abc")).StatusCode);
    }

    [Fact]
    public async Task UpperCasePath_ToACachedPage_RedirectsBeforeTheCache()
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var response = await client.GetAsync("/PRIVACY?culture=en");

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/privacy?culture=en", response.Headers.Location?.ToString());
        Assert.Equal(writes, site.Store.Writes);
    }

    [Fact]
    public async Task CanonicalAndHreflang_UsePublicBaseUrl_NotTheHostHeader()
    {
        using var client = site.Visitor();
        foreach (var (url, canonical) in new[]
                 {
                     ("/instructors", "/instructors"),
                     ("/instructors?culture=ar", "/instructors"),                 // the override: canonical is the bare address
                     ("/instructors?culture=en", "/instructors?culture=en")
                 })
        {
            using var request = Get(url);
            request.Headers.Host = "evil.example";

            var html = await (await client.SendAsync(request)).Content.ReadAsStringAsync();

            Assert.Contains($"<link rel=\"canonical\" href=\"{PublicBaseUrl}{canonical}\" />", html);
            Assert.Contains($"hreflang=\"en\" href=\"{PublicBaseUrl}/instructors?culture=en\"", html);
            Assert.Contains($"hreflang=\"ar\" href=\"{PublicBaseUrl}/instructors\"", html);
            Assert.Contains($"hreflang=\"x-default\" href=\"{PublicBaseUrl}/instructors\"", html);
            Assert.Contains($"<meta property=\"og:url\" content=\"{PublicBaseUrl}{canonical}\" />", html);
            Assert.DoesNotContain("evil.example", html);
        }
    }

    [Fact]
    public async Task RobotsTxt_IsOneCacheEntry_WhateverTheQueryOrHost()
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        for (var i = 0; i < 3; i++)
        {
            using var request = Get($"/robots.txt?x={i}");
            request.Headers.Host = $"host{i}.example";
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(writes + 1, site.Store.Writes);
    }

    private const string ArabicSlugPath = "/courses/%D8%AF%D9%88%D8%B1%D8%A9-%D8%A7%D9%84%D8%A8%D9%8A%D8%A7%D9%86%D8%A7%D8%AA";   // the course slug "دورة-البيانات" (data course)

    [Theory]
    [InlineData("/courses/canon-data", "/courses/canon-data?culture=en")]               // the bare English link on an Arabic page
    [InlineData("/courses/canon-data%20", "/courses/canon-data?culture=en")]
    [InlineData("/courses/canon-data%09", "/courses/canon-data?culture=en")]
    [InlineData("/courses/canon-data%E3%80%80", "/courses/canon-data?culture=en")]      // U+3000
    [InlineData("/courses/canon-data%20?page=2", "/courses/canon-data?page=2&culture=en")]  // the query is kept
    [InlineData("/courses/%20canon-data?culture=ar", ArabicSlugPath + "?culture=ar")]        // one hop to the Arabic link
    [InlineData("/courses/canon-data?culture=ar", ArabicSlugPath + "?culture=ar")]           // the English link asked in Arabic
    [InlineData(ArabicSlugPath + "?culture=en", "/courses/canon-data?culture=en")]           // the Arabic link asked in English
    [InlineData(ArabicSlugPath + "%20?culture=ar", ArabicSlugPath + "?culture=ar")]
    public async Task CourseSlugVariant_RedirectsToTheStoredSlug_AndIsNeverStored(string url, string location)
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
        Assert.Equal(writes, site.Store.Writes);
    }

    /// <summary>
    /// Review of audit item 12: a ?culture= that is not a language is an Arabic page, so the bare English link answers 301 to
    /// ?culture=en. Appending gave ?culture=xx&amp;culture=en, again not a language, and the redirect answered forever with a
    /// longer query. The culture pair is replaced: one hop, the other keys kept, and the target is the page.
    /// </summary>
    [Theory]
    [InlineData("?culture=xx", "?culture=en")]
    [InlineData("?culture=ar,en", "?culture=en")]
    [InlineData("?culture=xx&culture=yy", "?culture=en")]
    [InlineData("?Culture=xx&page=2", "?page=2&culture=en")]
    public async Task AnInvalidCulture_OnTheBareEnglishLink_IsReplaced_InOneRedirectToThePage(string query, string locationQuery)
    {
        var slug = await SeedOwnCourseAsync();   // its own pages, so the cache entries other tests count stay untouched
        using var client = site.Visitor();

        var response = await client.GetAsync($"/courses/{slug}{query}");
        var target = await client.GetAsync(response.Headers.Location);

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal($"/courses/{slug}{locationQuery}", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, target.StatusCode);
        Assert.Contains("<html lang=\"en\"", await target.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Security review of audit item 12 (INFO-01): the Arabic link asked in English under an encoded key (cultur%65=en,
    /// which the server reads as culture) kept the raw query, so the next page added another culture pair. Every course
    /// redirect writes the culture the request chose as ?culture=: one hop to the English page.
    /// </summary>
    [Fact]
    public async Task TheArabicLink_WithAnEncodedEnglishCultureKey_TakesOneHopToTheEnglishPage()
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor();

        var response = await client.GetAsync(ArabicSlugPath + "?cultur%65=en&page=2");
        var target = await client.GetAsync(response.Headers.Location);

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/courses/canon-data?page=2&culture=en", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, target.StatusCode);
        Assert.Contains("<html lang=\"en\"", await target.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The cookie-versus-variant decision, hop by hop, with the English cookie. A 301 never depends on the cookie (browsers
    /// keep it for everyone who shares the address): a letter-case variant is lowered before the course page sees it
    /// (LowercaseCachedPathMiddleware), and the bare lowercase English link is then the English page through the cookie; any
    /// other variant reaches the course page, whose one hop goes to the English address with ?culture=en.
    /// </summary>
    [Theory]
    [InlineData(true, "")]           // letter case: lowered, then the cookie gives the English page at the bare link
    [InlineData(false, "?culture=en")]   // trailing space: the course page's own hop
    public async Task ACourseSlugVariant_WithTheEnglishCookie_TakesTheDocumentedHops(bool upperCase, string locationQuery)
    {
        var slug = await SeedOwnCourseAsync();
        using var client = site.Visitor().InEnglish();

        var first = await client.GetAsync(upperCase ? $"/courses/{slug.ToUpperInvariant()}" : $"/courses/{slug}%20");
        var last = await client.GetAsync(first.Headers.Location);

        Assert.Equal(HttpStatusCode.MovedPermanently, first.StatusCode);
        Assert.Equal($"/courses/{slug}{locationQuery}", first.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        Assert.Contains("<html lang=\"en\"", await last.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>A published course with an English and an Arabic slug of its own; returns the English slug.</summary>
    private async Task<string> SeedOwnCourseAsync()
    {
        var slug = $"own-course-{Guid.NewGuid():N}";
        using var scope = site.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category($"Own {Guid.NewGuid():N}", "خاصة", $"own-{Guid.NewGuid():N}");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", $"own-{Guid.NewGuid():N}");
        var course = new Course("Own", $"دورة خاصة {Guid.NewGuid():N}", slug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        Assert.NotEqual(slug, course.SlugAr);
        return slug;
    }

    /// <summary>D5: with the English cookie the bare English link is the English page (no redirect).</summary>
    [Fact]
    public async Task TheBareEnglishLink_WithTheEnglishCookie_IsTheEnglishPage()
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor().InEnglish();

        var response = await client.GetAsync("/courses/canon-data");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"en\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>A course without an Arabic slug has one address: the bare one is its Arabic page, never redirected.</summary>
    [Fact]
    public async Task ACourseWithoutAnArabicSlug_IsTheArabicPage_AtItsOnlyAddress()
    {
        var slug = $"no-arabic-slug-{Guid.NewGuid():N}";
        using (var scope = site.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category($"Solo {Guid.NewGuid():N}", "منفرد", $"solo-{Guid.NewGuid():N}");
            var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", $"solo-{Guid.NewGuid():N}");
            var course = new Course("Solo", "منفردة", slug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, instructor, course);
            db.Entry(course).Property(nameof(Course.SlugAr)).CurrentValue = string.Empty;   // a course saved before Arabic slugs existed
            await db.SaveChangesAsync();
        }
        using var client = site.Visitor();

        var response = await client.GetAsync($"/courses/{slug}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"ar\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoredCourseSlugs_EnglishAndArabic_AreServedAndStoredOnce()
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var english = await client.GetAsync("/courses/canon-data?culture=en");
        var arabic = await client.GetAsync(ArabicSlugPath + "?culture=ar");
        var englishAgain = await client.GetAsync("/courses/canon-data?culture=en");

        Assert.Equal(HttpStatusCode.OK, english.StatusCode);
        Assert.Equal(HttpStatusCode.OK, arabic.StatusCode);
        Assert.Equal(HttpStatusCode.OK, englishAgain.StatusCode);
        Assert.Equal(writes + 2, site.Store.Writes);   // the second English visit is a cache hit
    }

    [Theory]
    [InlineData("/cour%C5%BFes/canon-data")]   // long s: routing matches it with "courses"
    [InlineData("/courses/canon-data/")]       // trailing slash: same page, other key
    public async Task PathOutsideTheCanonicalForm_IsServedButNeverStored(string url)
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var response = await client.GetAsync(url);

        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.MovedPermanently,
            $"{url} returned {response.StatusCode}");
        Assert.Equal(writes, site.Store.Writes);
    }

    [Theory]
    [InlineData("0196f2a47c1e7b3a9c2d1e2f3a4b5c6d")]                                              // N
    [InlineData("%7B0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d%7D")]                                    // B
    [InlineData("(0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d)")]                                        // P
    [InlineData("%7B0x0196f2a4,0x7c1e,0x7b3a,%7B0x9c,0x2d,0x1e,0x2f,0x3a,0x4b,0x5c,0x6d%7D%7D")]  // X
    [InlineData("%200196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d")]                                       // leading space
    [InlineData("0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d%09")]                                       // trailing tab
    [InlineData("0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d%E3%80%80")]                                 // trailing U+3000
    public async Task InstructorIdInAnyOtherGuidForm_RedirectsToTheDashedForm_AndIsNeverStored(string id)
    {
        using var client = site.Visitor();
        var writes = site.Store.Writes;

        var response = await client.GetAsync($"/instructors/{id}?culture=ar");

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/instructors/0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d?culture=ar", response.Headers.Location?.OriginalString);
        Assert.Equal(writes, site.Store.Writes);
    }

    // CodeQL #27-#28 and #307-#310: the canonical redirects are LocalRedirect results, so a query that looks like another
    // host stays a query on this site's address.
    private const string ForeignLookingQuery = "?x=//evil.com&culture=en";

    private static void AssertStaysOnTheSite(HttpResponseMessage response, string pathPrefix)
    {
        var location = response.Headers.Location?.OriginalString ?? "";
        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.StartsWith(pathPrefix, location, StringComparison.Ordinal);
        Assert.Contains("evil.com", location, StringComparison.Ordinal);   // the query is kept, as a query
        Assert.Contains("culture=en", location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CourseCanonicalRedirect_StaysOnTheSiteWhateverTheQuery()
    {
        await site.SeedCourseAsync();
        using var client = site.Visitor();

        AssertStaysOnTheSite(await client.GetAsync("/courses/canon-data%20" + ForeignLookingQuery), "/courses/canon-data?");
    }

    [Fact]
    public async Task BlogCanonicalRedirect_StaysOnTheSiteWhateverTheQuery()
    {
        var slug = $"canon-post-{Guid.NewGuid():N}";
        using (var scope = site.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category($"Blog {Guid.NewGuid():N}", "مدونة", $"blog-{Guid.NewGuid():N}");
            db.AddRange(category, new BlogPost("Canon post", "مقال", slug, "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        }
        using var client = site.Visitor();

        AssertStaysOnTheSite(await client.GetAsync($"/blog/{slug}%20{ForeignLookingQuery}"), $"/blog/{slug}?");
    }

    [Fact]
    public async Task InstructorProfile_NonCanonicalId_RedirectsToTheLocalCanonicalAddress()
    {
        using var client = site.Visitor();

        AssertStaysOnTheSite(await client.GetAsync("/instructors/0196f2a47c1e7b3a9c2d1e2f3a4b5c6d" + ForeignLookingQuery),
            "/instructors/0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d?");
    }

    [Fact]
    public async Task VerifySearchForm_RedirectsOnlyToALocalCertificatePath()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/verify?code=" + Uri.EscapeDataString("//evil.com/x"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/verify/%2F%2FEVIL.COM%2FX", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task CertificatePdf_IsLimitedPerIp()
    {
        using var client = site.Visitor();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/verify/MDK-NONE-{i}/pdf")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/verify/MDK-NONE-6/pdf")).StatusCode);
    }
}
