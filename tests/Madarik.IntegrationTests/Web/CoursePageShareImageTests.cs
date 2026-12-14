using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Audit R6: once the course's share card exists, og:image, twitter:image and the Course JSON-LD image all name it; before
/// that, all of them fall back the same way (an SVG cover gives the default picture).
/// </summary>
public sealed partial class CoursePageShareImageTests(CoursePageShareImageTests.Site site) : IClassFixture<CoursePageShareImageTests.Site>
{
    public sealed class Cards : ICourseShareImages
    {
        public HashSet<Guid> Drawn { get; } = [];
        public string? StoredPath(Guid courseId, bool arabic)
            => Drawn.Contains(courseId) ? $"/uploads/og/{courseId:N}-{(arabic ? "ar" : "en")}-0011223344556677.png" : null;
    }

    public sealed class Site : TestSite
    {
        public Cards Cards { get; } = new();

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.RemoveAll<ICourseShareImages>();
            services.AddSingleton<ICourseShareImages>(Cards);
        }

        public async Task<Guid> SeedCourseAsync(string slug)
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Data", "بيانات", $"{slug}-category");
            var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", $"{slug}-instructor");
            var course = new Course($"Course {slug}", $"دورة {slug}", slug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                10m, "/img/courses/csharp.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, instructor, course);
            await db.SaveChangesAsync();
            return course.Id;
        }
    }

    private static async Task<(string OgImage, string TwitterImage, string JsonLdImage)> ImagesAsync(HttpClient client, string slug)
    {
        var response = await client.GetAsync($"/courses/{slug}?culture=en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var og = WebUtility.HtmlDecode(OgImage().Match(html).Groups[1].Value);
        var twitter = WebUtility.HtmlDecode(TwitterImage().Match(html).Groups[1].Value);
        var course = JsonLd().Matches(html)
            .Select(m => JsonDocument.Parse(m.Groups[1].Value).RootElement)
            .Where(r => r.ValueKind == JsonValueKind.Array)
            .SelectMany(r => r.EnumerateArray())
            .Single(n => n.GetProperty("@type").GetString() == "Course");
        return (og, twitter, course.GetProperty("image").GetString()!);
    }

    [Fact]
    public async Task WithTheCard_OgTwitterAndJsonLd_AllNameIt()
    {
        var id = await site.SeedCourseAsync("card-drawn");
        site.Cards.Drawn.Add(id);

        var (og, twitter, jsonLd) = await ImagesAsync(site.Visitor(), "card-drawn");

        Assert.EndsWith($"/uploads/og/{id:N}-en-0011223344556677.png", og);
        Assert.Equal(og, twitter);
        Assert.Equal(og, jsonLd);
    }

    [Fact]
    public async Task BeforeTheCard_AllFallBackTheSameWay()
    {
        await site.SeedCourseAsync("card-pending");

        var (og, twitter, jsonLd) = await ImagesAsync(site.Visitor(), "card-pending");

        Assert.Contains("/img/og-default.png", og);
        Assert.Equal(og, twitter);
        Assert.Equal(og.Split('?')[0], jsonLd);   // the meta tag adds the ?v= file hash to site images
    }

    /// <summary>
    /// The Course JSON-LD url is the page's canonical link, character for character. On an English page that link keeps
    /// ?culture=en by the owner's decision (SeoLinks), so the JSON-LD keeps it too; the Arabic page has no query.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task TheCourseJsonLdUrl_IsTheCanonicalLink(string culture)
    {
        await site.SeedCourseAsync("canon-match");
        var client = site.Visitor();
        var response = await client.GetAsync($"/courses/canon-match?culture={culture}");
        if (response.StatusCode == HttpStatusCode.MovedPermanently)
            response = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        var canonical = WebUtility.HtmlDecode(Canonical().Match(html).Groups[1].Value);
        var course = JsonLd().Matches(html)
            .Select(m => JsonDocument.Parse(m.Groups[1].Value).RootElement)
            .Where(r => r.ValueKind == JsonValueKind.Array)
            .SelectMany(r => r.EnumerateArray())
            .Single(n => n.GetProperty("@type").GetString() == "Course");

        Assert.Equal(canonical, course.GetProperty("url").GetString());
        Assert.Equal(culture == "en", canonical.EndsWith("?culture=en", StringComparison.Ordinal));
        Assert.Equal(culture == "ar", !canonical.Contains("culture", StringComparison.Ordinal));
    }

    [GeneratedRegex("<link rel=\"canonical\" href=\"([^\"]+)\"")]
    private static partial Regex Canonical();

    [GeneratedRegex("<meta property=\"og:image\" content=\"([^\"]+)\"")]
    private static partial Regex OgImage();

    [GeneratedRegex("<meta name=\"twitter:image\" content=\"([^\"]+)\"")]
    private static partial Regex TwitterImage();

    [GeneratedRegex(@"<script type=""application/ld\+json""[^>]*>(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex JsonLd();
}
