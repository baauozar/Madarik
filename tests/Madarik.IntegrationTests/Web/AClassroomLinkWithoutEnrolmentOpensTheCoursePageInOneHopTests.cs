using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Audit items 7 and 12: a classroom link for a course the student is not enrolled in sends them to the public course
/// page with a notice. It used to redirect to /courses/{the slug from the URL}, which then answered a second 301 to the
/// address of the page language; it now goes straight there (SeoLinks.CoursePath), keeping a ?culture= from the URL.
/// </summary>
public sealed class AClassroomLinkWithoutEnrolmentOpensTheCoursePageInOneHopTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    private static readonly Dictionary<string, string> Ar =
        RepoPaths.LoadResx("SharedResource.ar.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    private async Task<Course> SeedCourseAsync()
    {
        var ownerId = await site.CreateUserAsync();
        var category = new Category($"Data {Guid.NewGuid():N}", "بيانات", $"data-{Guid.NewGuid():N}");
        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", null, ownerId);
        var course = new Course("Data Course", $"دورة البيانات {Guid.NewGuid():N}", $"data-course-{Guid.NewGuid():N}", "Valid description here.",
            "وصف صالح هنا.", 0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        await site.WithDbAsync(db =>
        {
            db.AddRange(category, owner, course);
            return db.SaveChangesAsync();
        });
        return course;
    }

    [Theory]
    [InlineData("", "ar")]
    [InlineData("?culture=en", "en")]
    public async Task ANotEnrolledStudent_IsSentToTheCoursePageOfThePageLanguage_InOneRedirect(string query, string lang)
    {
        var course = await SeedCourseAsync();
        using var student = site.Browser(await site.CreateUserAsync(twoFactor: false), AppRoles.Student);

        var redirect = await student.GetAsync($"/student/classroom/{course.Slug}{query}");

        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        var expected = lang == "ar"
            ? SeoLinks.ForCourse(course.Slug, course.SlugAr).Arabic
            : $"/courses/{course.Slug}?culture=en";
        Assert.Equal(expected, redirect.Headers.Location?.OriginalString);

        var page = await student.GetAsync(redirect.Headers.Location);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);   // the target is the canonical page: no second hop
        Assert.Contains($"<html lang=\"{lang}\"", html, StringComparison.Ordinal);
        Assert.Contains((lang == "ar" ? Ar : En)["Ctl_StudentClassroom_NotEnrolled"], html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClassroomLinkForACourseThatDoesNotExist_Answers404()
    {
        using var student = site.Browser(await site.CreateUserAsync(twoFactor: false), AppRoles.Student);

        var response = await student.GetAsync($"/student/classroom/no-such-course-{Guid.NewGuid():N}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
