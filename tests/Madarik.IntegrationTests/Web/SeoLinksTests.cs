using System.Net;
using System.Xml.Linq;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.Middlewares;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Owner decision (audit item 12): Arabic is the default language, so the Arabic page is canonical to its bare address and the
/// English page to its address with ?culture=en; hreflang matches both and x-default is the Arabic page;
/// the origin comes from App:PublicBaseUrl; paths are lower case; and search results do not enter the cache.
/// </summary>
public sealed class SeoLinksTests(TestSite site) : IClassFixture<TestSite>
{
    private const string Base = "https://madarik.example";

    [Fact]
    public void ArabicPage_IsSelfCanonical_WithNoQuery()
    {
        Assert.Equal($"{Base}/courses", SeoLinks.Build(Base, SeoLinks.ForPath("/courses"), isArabic: true).Canonical);
        Assert.Equal($"{Base}/", SeoLinks.Build(Base + "/", SeoLinks.ForPath("/"), isArabic: true).Canonical);

        // The Arabic course page lives at its Arabic slug; without one, at the English slug.
        var course = SeoLinks.Build(Base, SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة"), isArabic: true);
        Assert.Equal($"{Base}/courses/{Uri.EscapeDataString("المعمارية-النظيفة")}", course.Canonical);
        Assert.DoesNotContain("culture", course.Canonical);
        Assert.Equal($"{Base}/courses/clean-architecture",
            SeoLinks.Build(Base, SeoLinks.ForCourse("clean-architecture", ""), isArabic: true).Canonical);
        Assert.Equal("ar_SA", course.OgLocale);
        Assert.Equal("en_US", course.OgLocaleAlternate);
    }

    [Fact]
    public void EnglishPage_IsSelfCanonical_WithCultureEn()
    {
        var page = SeoLinks.Build(Base, SeoLinks.ForPath("/blog/Some-Post/"), isArabic: false);
        Assert.Equal($"{Base}/blog/some-post?culture=en", page.Canonical);
        Assert.Equal($"{Base}/courses/clean-architecture?culture=en",
            SeoLinks.Build(Base, SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة"), isArabic: false).Canonical);
        Assert.Equal("en_US", page.OgLocale);
        Assert.Equal("ar_SA", page.OgLocaleAlternate);
    }

    [Fact]
    public void HreflangPair_MatchesTheCanonicals()
    {
        var paths = SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة");
        var english = SeoLinks.Build(Base, paths, isArabic: false);
        var arabic = SeoLinks.Build(Base, paths, isArabic: true);

        // Both language versions list the same pair, and each version's canonical is its own entry in it.
        Assert.Equal(english.English, arabic.English);
        Assert.Equal(english.Arabic, arabic.Arabic);
        Assert.Equal(english.Canonical, english.English);
        Assert.Equal(arabic.Canonical, arabic.Arabic);
        Assert.Equal(english.Arabic, english.XDefault);
        Assert.Equal(arabic.Arabic, arabic.XDefault);
        // The rendered tags are checked on a real page in PublicSiteRequestTests.CanonicalAndHreflang_UsePublicBaseUrl_NotTheHostHeader.
    }

    [Fact]
    public void Canonical_UsesPublicBaseUrl_NotTheHostHeader()
    {
        // The builder takes no request at all: the host can only come from App:PublicBaseUrl.
        Assert.Equal($"{Base}/courses", SeoLinks.Build(Base + "/", SeoLinks.ForPath("/courses"), isArabic: true).Canonical);
        Assert.Equal("/evil.example/x", SeoLinks.NormalizePath("//evil.example/x"));        // never a protocol-relative URL
        Assert.Equal("/courses/a%20b%22%3E", SeoLinks.NormalizePath("/courses/A b\">"));   // encoded, not echoed
    }

    /// <summary>
    /// Nothing that renders links, structured data, the sitemap or robots.txt reads the Host header: each page, asked for
    /// under a forged host, names only App:PublicBaseUrl (appsettings.Testing.json).
    /// </summary>
    [Fact]
    public async Task EveryPageWithAbsoluteLinks_IgnoresAForgedHostHeader()
    {
        string courseSlug = $"host-course-{Guid.NewGuid():N}", postSlug = $"host-post-{Guid.NewGuid():N}";
        var instructor = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", "/a.jpg", $"host-{Guid.NewGuid():N}");
        using (var scope = site.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category($"Host {Guid.NewGuid():N}", "مضيف", $"host-{Guid.NewGuid():N}");
            db.AddRange(category, instructor,
                new Course("Host course", "دورة المضيف", courseSlug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                    10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published),
                new BlogPost("Host post", "مقال المضيف", postSlug, "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        }
        using var client = site.Visitor();

        string[] pages =
        [
            "/", "/?culture=en", $"/courses/{courseSlug}?culture=en", $"/blog/{postSlug}?culture=ar", $"/instructors/{instructor.Id}",
            "/sitemap.xml", "/robots.txt"
        ];
        foreach (var page in pages)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page);
            request.Headers.Host = "evil.example";
            var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page} returned {response.StatusCode}");
            Assert.Contains("https://madarik.example", body, StringComparison.Ordinal);
            Assert.DoesNotContain("evil.example", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Sitemap_ListsBothLanguagesWithAlternates()
    {
        var xml = SitemapBuilder.Build(Base + "/",
            [new SitemapPage(SeoLinks.ForPath("/courses")), new SitemapPage(SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة"))]);

        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        XNamespace xhtml = "http://www.w3.org/1999/xhtml";
        var urls = doc.Root!.Elements(ns + "url").ToList();

        Assert.Equal(
            [
                $"{Base}/courses",
                $"{Base}/courses?culture=en",
                $"{Base}/courses/{Uri.EscapeDataString("المعمارية-النظيفة")}",
                $"{Base}/courses/clean-architecture?culture=en"
            ],
            urls.Select(u => u.Element(ns + "loc")!.Value));

        foreach (var url in urls)
        {
            var alternates = url.Elements(xhtml + "link").ToDictionary(l => l.Attribute("hreflang")!.Value, l => l.Attribute("href")!.Value);
            Assert.Equal(["en", "ar", "x-default"], alternates.Keys);
            Assert.Contains(url.Element(ns + "loc")!.Value, alternates.Values);   // each URL lists itself among its alternates
            Assert.Equal(alternates["ar"], alternates["x-default"]);
        }
    }

    [Fact]
    public void SitemapLastmod_IsTheContentDate_NotTheRequestTime()
    {
        var edited = new DateTime(2026, 10, 5, 13, 0, 0, DateTimeKind.Utc);
        var xml = SitemapBuilder.Build(Base,
            [new SitemapPage(SeoLinks.ForPath("/about-us")), new SitemapPage(SeoLinks.ForPath("/blog/post"), edited)]);

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urls = XDocument.Parse(xml).Root!.Elements(ns + "url").ToList();

        // A static page has no date it could honestly claim; a post or course carries its own (both language entries).
        Assert.All(urls.Take(2), u => Assert.Null(u.Element(ns + "lastmod")));
        Assert.All(urls.Skip(2), u => Assert.Equal("2026-10-05", u.Element(ns + "lastmod")!.Value));
    }

    // ═══════════ one address per page ═══════════

    [Fact]
    public void StoredCourseSlug_EnglishOrArabic_IsServedAsIs_InItsOwnLanguage()
    {
        // The Arabic slug on an Arabic page (bare, or the ?culture=ar override).
        Assert.Null(SeoLinks.CourseRedirectPath("المعمارية-النظيفة", "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: true));
        Assert.Null(SeoLinks.CourseRedirectPath("المعمارية-النظيفة", "clean-architecture", "المعمارية-النظيفة", "ar", isArabicPage: true));
        // The English slug in English: ?culture=en, or the English cookie on a bare URL.
        Assert.Null(SeoLinks.CourseRedirectPath("clean-architecture", "clean-architecture", "المعمارية-النظيفة", "en", isArabicPage: false));
        Assert.Null(SeoLinks.CourseRedirectPath("clean-architecture", "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: false));
    }

    /// <summary>D5: the bare English slug on an Arabic page (no ?culture=, no English cookie) moves to its English address.</summary>
    [Fact]
    public void BareEnglishSlug_OnAnArabicPage_MovesToTheEnglishAddressWithCultureEn()
        => Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: true),
            SeoLinks.CourseRedirectPath("clean-architecture", "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: true));

    [Fact]
    public void ACourseWithoutAnArabicSlug_IsServedInArabic_AtItsOnlyAddress()
        => Assert.Null(SeoLinks.CourseRedirectPath("clean-architecture", "clean-architecture", "", null, isArabicPage: true));

    [Fact]
    public void CultureAr_OnTheEnglishSlug_MovesToTheArabicSlug_AndCultureEn_OnTheArabicSlug_ToTheEnglishOne()
    {
        Assert.Equal(new CourseRedirect($"/courses/{Uri.EscapeDataString("المعمارية-النظيفة")}", AddEnglishQuery: false),
            SeoLinks.CourseRedirectPath("clean-architecture", "clean-architecture", "المعمارية-النظيفة", "ar", isArabicPage: true));
        Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: false),
            SeoLinks.CourseRedirectPath("المعمارية-النظيفة", "clean-architecture", "المعمارية-النظيفة", "en", isArabicPage: false));
    }

    [Theory]
    [InlineData("clean-architecture ")]         // trailing %20
    [InlineData("clean-architecture\t")]        // trailing %09
    [InlineData("clean-architecture　")]    // trailing ideographic space
    [InlineData(" clean-architecture")]
    [InlineData("Clean-Architecture")]
    [InlineData("clean­architecture")]     // soft hyphen, ignored by the SQL collation
    public void CourseSlugVariant_RedirectsToTheEnglishAddress_InOneHop(string requested)
    {
        // Without ?culture= the target is the English address with it, whatever the cookie says (a 301 browsers keep).
        Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: true),
            SeoLinks.CourseRedirectPath(requested, "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: true));
        Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: true),
            SeoLinks.CourseRedirectPath(requested, "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: false));
        // ?culture=en is already in the query the redirect keeps.
        Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: false),
            SeoLinks.CourseRedirectPath(requested, "clean-architecture", "المعمارية-النظيفة", "en", isArabicPage: false));
    }

    [Theory]
    [InlineData("المعمارية-النظيفة ")]
    [InlineData("المعمارية-النظيفة　")]
    [InlineData("المعمـارية-النظيفة")]         // tatweel, ignored by the SQL collation
    public void ArabicCourseSlugVariant_RedirectsToTheArabicSlug(string requested)
        => Assert.Equal($"/courses/{Uri.EscapeDataString("المعمارية-النظيفة")}",
            SeoLinks.CourseRedirectPath(requested, "clean-architecture", "المعمارية-النظيفة", null, isArabicPage: true)?.Path);

    [Fact]
    public void Variant_OfACourseWithoutAnArabicSlug_RedirectsToItsOnlyAddress_WithNoCulture()
        => Assert.Equal(new CourseRedirect("/courses/clean-architecture", AddEnglishQuery: false),
            SeoLinks.CourseRedirectPath("clean-architecture ", "clean-architecture", "", null, isArabicPage: true));

    [Theory]
    [InlineData("first-post", null)]
    [InlineData("first-post ", "/blog/first-post")]
    [InlineData("First-Post", "/blog/first-post")]
    [InlineData("first-post　", "/blog/first-post")]
    public void BlogSlugVariant_RedirectsToTheStoredSlug(string requested, string? expected)
        => Assert.Equal(expected, SeoLinks.BlogRedirectPath(requested, "first-post"));

    // ═══════════ casing and the output cache ═══════════

    private sealed class RecordingStore : IOutputCacheStore
    {
        private readonly Dictionary<string, byte[]> _entries = new();
        public List<string> Reads { get; } = [];
        public List<string> Writes { get; } = [];

        public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
        {
            Reads.Add(key);
            return ValueTask.FromResult(_entries.TryGetValue(key, out var value) ? value : null);
        }

        public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
        {
            Writes.Add(key);
            _entries[key] = value;
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<(IHost Host, RecordingStore Store, Func<int> Executions)> StartCachedSiteAsync()
    {
        var store = new RecordingStore();
        var executions = 0;
        var host = new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddPublicOutputCache();   // the same policies Program.cs registers
                    services.AddSingleton<IOutputCacheStore>(store);
                })
                .Configure(app =>
                {
                    app.UseMiddleware<HeadAsGetMiddleware>();
                    app.UseRouting();
                    app.UseMiddleware<LowercaseCachedPathMiddleware>();
                    app.UseOutputCache();
                    app.UseEndpoints(e =>
                    {
                        e.MapGet("/courses", async context =>
                        {
                            Interlocked.Increment(ref executions);
                            await context.Response.WriteAsync($"<link rel=\"canonical\" href=\"{SeoLinks.Build(Base, SeoLinks.ForPath(context.Request.Path), isArabic: true).Canonical}\" />");
                        }).CacheOutput(PublicOutputCache.Policy);
                        // ℂ (U+2102) is upper case but has no lower-case form.
                        e.MapGet("/ℂ-notes", () => "notes").CacheOutput(PublicOutputCache.Policy);
                        e.MapGet("/verify/{code}", (string code) => code);   // not output-cached: the code's case is left alone
                    });
                }))
            .Build();
        await host.StartAsync();
        return (host, store, () => Volatile.Read(ref executions));
    }

    private static Task<HttpContext> SendAsync(IHost host, string path, string query = "", string method = "GET")
        => host.GetTestServer().SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Path = path;
            c.Request.QueryString = new QueryString(query);
            c.Connection.RemoteIpAddress = IPAddress.Loopback;
        });

    [Fact]
    public async Task UpperCasePath_RedirectsToLowerCase_AndNeverReachesTheCache()
    {
        var (host, store, executions) = await StartCachedSiteAsync();
        using (host)
        {
            var upper = await SendAsync(host, "/COURSES", "?page=2");
            Assert.Equal(StatusCodes.Status301MovedPermanently, upper.Response.StatusCode);
            Assert.Equal("/courses?page=2", upper.Response.Headers.Location.ToString());
            Assert.Equal(0, executions());
            Assert.Empty(store.Reads);
            Assert.Empty(store.Writes);

            var head = await SendAsync(host, "/Courses", method: HttpMethods.Head);
            Assert.Equal(StatusCodes.Status301MovedPermanently, head.Response.StatusCode);

            var lower = await SendAsync(host, "/courses");
            Assert.Equal(200, lower.Response.StatusCode);
            Assert.Contains($"href=\"{Base}/courses\"", await new StreamReader(lower.Response.Body).ReadToEndAsync());
            Assert.Single(store.Writes);

            // Pages without output caching keep their case (certificate codes, token links).
            var verify = await SendAsync(host, "/verify/MDK-ABCD");
            Assert.Equal(200, verify.Response.StatusCode);
        }
    }

    [Fact]
    public async Task UpperCaseLetterWithoutALowerCaseForm_IsServed_NotRedirectedForever()
    {
        var (host, store, _) = await StartCachedSiteAsync();
        using (host)
        {
            var page = await SendAsync(host, "/ℂ-notes");

            Assert.Equal(200, page.Response.StatusCode);
            // Served, but outside the path alphabet the cache accepts (PublicOutputCache.IsCanonicalPath): never stored.
            Assert.Empty(store.Writes);
        }
    }

    [Fact]
    public async Task SearchResults_AreNotStoredInOutputCache()
    {
        var (host, store, executions) = await StartCachedSiteAsync();
        using (host)
        {
            await SendAsync(host, "/courses", "?q=sql");
            await SendAsync(host, "/courses", "?q=sql");
            Assert.Equal(2, executions());     // each search reaches the page
            Assert.Empty(store.Writes);

            await SendAsync(host, "/courses", "?page=2");
            await SendAsync(host, "/courses", "?page=2");
            Assert.Equal(3, executions());     // browsing is still served from the cache
            Assert.Single(store.Writes);
        }
    }
}
