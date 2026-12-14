using System.Net;
using System.Xml.Linq;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// /blog/feed answered 404. The journal now has an Atom feed in each language, with canonical article links: /blog/feed is
/// Arabic (the default language), /blog/feed?culture=en English.
/// </summary>
public sealed class JournalFeedTests(JournalFeedTests.Site site) : IClassFixture<JournalFeedTests.Site>
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    public sealed class Site : TestSite
    {
        private Task? _seeded;

        public Task SeedAsync() => _seeded ??= SeedOnceAsync();

        private async Task SeedOnceAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Security", "الأمن", "feed-security");
            db.AddRange(category, new BlogPost("Strict CSP <in practice>", "سياسة أمان صارمة", "strict-csp", "Why inline scripts go.",
                "لماذا نمنع السكربتات المضمنة.", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Tariq", "طارق"));
            await db.SaveChangesAsync();
        }
    }

    private async Task<(HttpResponseMessage Response, XElement Feed)> GetAsync(string url)
    {
        await site.SeedAsync();
        using var client = site.Visitor();
        var response = await client.GetAsync(url);
        return (response, XElement.Parse(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task TheEnglishFeed_ListsTheArticle_WithItsCanonicalLink()
    {
        var (response, feed) = await GetAsync("/blog/feed?culture=en");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/atom+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("en", (string?)feed.Attribute(XNamespace.Xml + "lang"));
        var entry = Assert.Single(feed.Elements(Atom + "entry"));
        Assert.Equal("Strict CSP <in practice>", (string?)entry.Element(Atom + "title"));
        Assert.EndsWith("/blog/strict-csp?culture=en", (string?)entry.Element(Atom + "id"), StringComparison.Ordinal);
        Assert.Equal("Tariq", (string?)entry.Element(Atom + "author")?.Element(Atom + "name"));
        Assert.EndsWith("/blog/feed?culture=en",
            (string?)feed.Elements(Atom + "link").Single(l => (string?)l.Attribute("rel") == "self").Attribute("href"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/blog/feed")]
    [InlineData("/blog/feed?culture=ar")]
    public async Task TheArabicFeed_IsInArabic_AndLinksToTheArabicPages(string url)
    {
        var (_, feed) = await GetAsync(url);

        Assert.Equal("ar", (string?)feed.Attribute(XNamespace.Xml + "lang"));
        var entry = Assert.Single(feed.Elements(Atom + "entry"));
        Assert.Equal("سياسة أمان صارمة", (string?)entry.Element(Atom + "title"));
        Assert.EndsWith("/blog/strict-csp", (string?)entry.Element(Atom + "id"), StringComparison.Ordinal);
        Assert.Equal("طارق", (string?)entry.Element(Atom + "author")?.Element(Atom + "name"));
        Assert.EndsWith("/blog/feed",
            (string?)feed.Elements(Atom + "link").Single(l => (string?)l.Attribute("rel") == "self").Attribute("href"), StringComparison.Ordinal);
    }
}
