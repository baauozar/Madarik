// JSON-LD must use the real schema.org keywords: "@context" and "@type", never "context" / "type".
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

public class StructuredDataTests
{
    private const string Base = "https://example.test";

    private static void AssertKeywords(string json)
    {
        Assert.Contains("\"@type\"", json);
        Assert.Contains("\"@context\"", json);
        Assert.DoesNotContain("\"type\"", json);
        Assert.DoesNotContain("\"context\"", json);
    }

    [Fact]
    public void JsonLd_UsesAtTypeAndAtContext_ForEveryNode()
    {
        AssertKeywords(StructuredData.Organization("Madarik", Base));
        AssertKeywords(StructuredData.Course(Base, $"{Base}/courses/course", "Course", "Desc", 10m, "Teacher", null, 4.5m, 3, "en"));
        AssertKeywords(StructuredData.Article(Base, $"{Base}/blog/post", "Head", "Desc", "Author", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null));
        AssertKeywords(StructuredData.Person(Base, $"{Base}/instructors/1", "Name", "Title", null));
    }

    [Fact]
    public void CourseJsonLd_PointsAtTheCanonicalOfTheRenderedLanguage()
    {
        var links = SeoLinks.Build(Base, SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة"), isArabic: true);

        var json = StructuredData.Course(Base, links.Canonical, "Course", "Desc", 10m, "Teacher", null, 4.5m, 3, "ar");

        Assert.Contains($"\"url\":\"{links.Canonical}\"", System.Text.RegularExpressions.Regex.Unescape(json));
        Assert.DoesNotContain("culture", json);   // the Arabic canonical is the bare address

        var english = SeoLinks.Build(Base, SeoLinks.ForCourse("clean-architecture", "المعمارية-النظيفة"), isArabic: false);
        var englishJson = StructuredData.Course(Base, english.Canonical, "Course", "Desc", 10m, "Teacher", null, 4.5m, 3, "en");
        Assert.Contains($"\"url\":\"{Base}/courses/clean-architecture?culture=en\"", System.Text.RegularExpressions.Regex.Unescape(englishJson));
    }

    private static System.Text.Json.JsonElement First(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement[0];

    [Fact]
    public void ArticleJsonLd_UsesARasterCover_AndNeverAnSvg()
    {
        var published = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string ImageFor(string? cover)
            => First(StructuredData.Article(Base, $"{Base}/blog/post", "Head", "Desc", "Author", published, cover)).GetProperty("image").GetString()!;

        Assert.Equal($"{Base}/uploads/blog/cover.webp", ImageFor("/uploads/blog/cover.webp"));
        Assert.Equal($"{Base}/img/og-default.png", ImageFor("/img/blog/journal-cover-1.svg"));   // rich results refuse SVG
        Assert.Equal($"{Base}/img/og-default.png", ImageFor(null));
        Assert.Equal(StructuredData.ShareImage(Base, "/img/blog/journal-cover-1.svg"), ImageFor("/img/blog/journal-cover-1.svg"));   // same as og:image
    }

    [Fact]
    public void TheProviderAndThePublisher_CarryTheSiteUrl()
    {
        var course = First(StructuredData.Course(Base, $"{Base}/courses/c", "Course", "Desc", 10m, "Teacher", null, 4.5m, 3, "en"));
        var article = First(StructuredData.Article(Base, $"{Base}/blog/post", "Head", "Desc", "Author", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null));

        Assert.Equal(Base, course.GetProperty("provider").GetProperty("url").GetString());
        Assert.Equal(Base, article.GetProperty("publisher").GetProperty("url").GetString());
    }

    /// <summary>Google wants a raster logo: the Organization and the Article publisher name the 512px PNG icon, never an SVG.</summary>
    [Fact]
    public void TheLogos_AreTheRasterIcon()
    {
        var organization = System.Text.Json.JsonDocument.Parse(StructuredData.Organization("Madarik", Base)).RootElement;
        var article = First(StructuredData.Article(Base, $"{Base}/blog/post", "Head", "Desc", "Author", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null));

        Assert.Equal($"{Base}/img/icon-512.png", organization.GetProperty("logo").GetString());
        Assert.Equal($"{Base}/img/icon-512.png", article.GetProperty("publisher").GetProperty("logo").GetProperty("url").GetString());
        Assert.True(File.Exists(RepoPaths.WebUi("wwwroot", "img", "icon-512.png")));
    }

    [Fact]
    public void CourseJsonLd_TakesTheShareCard_LikeOgImage()
    {
        const string card = "/uploads/og/0123456789abcdef0123456789abcdef-en-0011223344556677.png";

        var json = First(StructuredData.Course(Base, $"{Base}/courses/c", "Course", "Desc", 10m, "Teacher", card, 4.5m, 3, "en"));

        Assert.Equal(StructuredData.ShareImage(Base, card), json.GetProperty("image").GetString());
        Assert.Equal($"{Base}{card}", json.GetProperty("image").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/img/avatar.svg")]
    public void PersonJsonLd_WithoutAPhoto_HasNoImage(string? photoUrl)
    {
        var json = StructuredData.Person(Base, $"{Base}/instructors/1", "Name", "Title", photoUrl);

        Assert.DoesNotContain("\"image\"", json);
        Assert.DoesNotContain("og-default", json);
    }

    [Fact]
    public void PersonJsonLd_WithAPhoto_PointsAtItsAbsoluteUrl()
    {
        var json = StructuredData.Person(Base, $"{Base}/instructors/1", "Name", "Title", "/uploads/avatars/a.webp");

        Assert.Contains($"\"image\":\"{Base}/uploads/avatars/a.webp\"", json);
    }
}
