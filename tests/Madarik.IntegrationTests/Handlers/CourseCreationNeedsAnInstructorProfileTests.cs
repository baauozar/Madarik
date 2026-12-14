using System.Net;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Owner decision: an account with the Instructor role but no InstructorProfile (an admin) is not offered "create course"
/// in the instructor area, and both create endpoints send it back to the instructor dashboard with a notice instead of
/// the handler's 404. An instructor with a profile still sees and uses the action.
/// </summary>
public sealed class CourseCreationNeedsAnInstructorProfileTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string CreateLink = "href=\"/instructor/courses/create\"";

    private static Dictionary<string, string> Resx(string file) =>
        RepoPaths.LoadResx(file).GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Instructor)]
    public async Task CreateCoursePage_WithoutAProfile_RedirectsToTheDashboardWithANotice(string role)
    {
        var en = Resx("SharedResource.en.resx");
        var userId = await site.CreateUserAsync();
        using var browser = site.Browser(userId, role).InEnglish();

        var response = await browser.GetAsync("/instructor/courses/create");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/instructor", response.Headers.Location?.OriginalString);
        var dashboard = WebUtility.HtmlDecode(await browser.GetStringAsync("/instructor"));
        Assert.Contains(en["Notice_NoPermission"], dashboard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateCoursePost_WithoutAProfile_RedirectsToTheDashboard_AndCreatesNothing()
    {
        var ar = Resx("SharedResource.ar.resx");
        var userId = await site.CreateUserAsync();
        using var browser = site.Browser(userId, AppRoles.Admin);
        var form = await browser.GetStringAsync("/instructor/profile");

        var response = await browser.PostAsync("/instructor/courses/create?culture=ar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["TitleEn"] = "A course without an owner",
            ["TitleAr"] = "دورة بلا مالك",
            ["DescriptionEn"] = "A description that is long enough.",
            ["DescriptionAr"] = "وصف طويل بما يكفي لهذه الدورة.",
            ["Price"] = "10",
            ["CategoryId"] = Guid.NewGuid().ToString(),
            ["TotalDurationMinutes"] = "60"
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/instructor?culture=ar", response.Headers.Location?.OriginalString);   // the page language travels on
        // The post was in Arabic, so the notice on the next page is too.
        var dashboard = WebUtility.HtmlDecode(await browser.GetStringAsync("/instructor"));
        Assert.Contains(ar["Notice_NoPermission"], dashboard, StringComparison.Ordinal);
        await site.WithDbAsync(async db => Assert.False(await db.Courses.AnyAsync(c => c.TitleEn == "A course without an owner")));
    }

    [Theory]
    [InlineData("/instructor")]
    [InlineData("/instructor/courses")]
    [InlineData("/instructor/curriculum")]
    public async Task InstructorPages_WithoutAProfile_HideTheCreateCourseAction(string path)
    {
        var userId = await site.CreateUserAsync();
        using var browser = site.Browser(userId, AppRoles.Admin);

        var response = await browser.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(CreateLink, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/instructor")]
    [InlineData("/instructor/courses")]
    [InlineData("/instructor/curriculum")]
    public async Task InstructorPages_WithAProfile_OfferTheCreateCourseAction(string path)
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);

        var html = await browser.GetStringAsync(path);

        Assert.Contains(CreateLink, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateCoursePage_WithAProfile_ShowsTheForm()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);

        var response = await browser.GetAsync("/instructor/courses/create");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("name=\"TitleEn\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
