using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// F16: the "save for later" sign-in link echoed the whole query string, while the public cache varies only by a few
/// keys. The first visitor's made-up query (?utm=..., any text) was then served to everyone who got that cached copy.
/// The way back keeps the keys the cache varies by and nothing else.
/// </summary>
public sealed partial class CachedSignInLinksCarryOnlyKeyedQueryTests(TestSite site) : IClassFixture<TestSite>
{
    private async Task<string> SeedCourseAsync()
    {
        var slug = $"saved-{Guid.NewGuid():N}";
        using var scope = site.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category("Data", "بيانات", $"{slug}-category");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", $"{slug}-instructor");
        var course = new Course($"Course {slug}", $"دورة {slug}", slug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
            10m, "/img/courses/csharp.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        return slug;
    }

    [Fact]
    public async Task TheSaveLink_KeepsTheLanguage_AndDropsQueryKeysTheCacheIgnores()
    {
        var slug = await SeedCourseAsync();
        using var visitor = site.Visitor();

        var response = await visitor.GetAsync($"/courses/{slug}?culture=en&utm_source=PLANTED-MARK&note=%3Cb%3Ehi%3C%2Fb%3E");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        var link = SaveLink().Match(html);
        Assert.True(link.Success, "no sign-in link on the save button");
        var returnUrl = Uri.UnescapeDataString(WebUtility.HtmlDecode(link.Groups[1].Value));
        Assert.Equal($"/courses/{slug}?culture=en", returnUrl);
        Assert.DoesNotContain("PLANTED-MARK", html, StringComparison.Ordinal);
    }

    [GeneratedRegex("<a class=\"save-toggle\" href=\"/account/login\\?returnUrl=([^\"&]+)")]
    private static partial Regex SaveLink();
}
