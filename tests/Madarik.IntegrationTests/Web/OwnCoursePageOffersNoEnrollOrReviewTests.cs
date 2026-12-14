using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// SEC-01, the page side: an instructor who keeps the Student role opens their own course page and gets a notice instead of
/// the enroll button or the review form (the handlers refuse both anyway).
/// </summary>
public sealed class OwnCoursePageOffersNoEnrollOrReviewTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task TheCourseOwner_SeesNoEnrollButtonOrReviewForm_OnTheirOwnCoursePage()
    {
        var owner = await site.CreateInstructorWithProfileAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        Course course = null!;
        await site.WithDbAsync(async db =>
        {
            var category = new Category("Eng " + tag, "هندسة " + tag, "eng-" + tag);
            db.Add(category);
            await db.SaveChangesAsync();
            var profile = db.InstructorProfiles.Single(p => p.ApplicationUserId == owner);
            course = new Course("Own " + tag, "خاصة " + tag, "own-" + tag, "Valid description here.", "وصف صالح هنا.", 30m, "/t.jpg",
                "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published);
            db.Add(course);
            // An enrolment from before they owned it: the review form still stays hidden.
            db.Enrollments.Add(new Enrollment(owner, course.Id, "Lina", "لينا"));
            await db.SaveChangesAsync();
        });

        using var browser = site.Browser(owner, AppRoles.Student).InEnglish();
        var html = await browser.GetStringAsync($"/courses/{course.Slug}");

        Assert.Contains("data-own-course", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"/checkout/{course.Id}", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("name=\"rating\"", html, StringComparison.Ordinal);

        using var student = site.Browser(await site.CreateUserAsync(), AppRoles.Student).InEnglish();
        Assert.DoesNotContain("data-own-course", await student.GetStringAsync($"/courses/{course.Slug}"), StringComparison.Ordinal);
    }
}
