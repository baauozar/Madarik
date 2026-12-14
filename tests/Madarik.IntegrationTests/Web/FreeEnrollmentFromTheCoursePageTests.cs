using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// a free course is enrolled from its own page in one post (no receipt page) and opens the classroom; a paid
/// course posted to the same address creates nothing and goes to the checkout page.
/// </summary>
public sealed class FreeEnrollmentFromTheCoursePageTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private async Task<(Course Free, Course Paid)> SeedAsync()
    {
        var instructorUser = await site.CreateUserAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        Course free = null!, paid = null!;
        await site.WithDbAsync(async db =>
        {
            var category = new Category("Eng " + tag, "هندسة " + tag, "eng-" + tag);
            var profile = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, instructorUser);
            db.AddRange(category, profile);
            await db.SaveChangesAsync();
            free = new Course("Free " + tag, "مجانية " + tag, "free-" + tag, "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg",
                "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published);
            paid = new Course("Paid " + tag, "مدفوعة " + tag, "paid-" + tag, "Valid description here.", "وصف صالح هنا.", 30m, "/t.jpg",
                "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published);
            db.AddRange(free, paid);
            await db.SaveChangesAsync();
        });
        return (free, paid);
    }

    private static async Task<HttpResponseMessage> PostFreeAsync(HttpClient browser, Course pageOf, Guid courseId)
    {
        var page = await browser.GetStringAsync($"/courses/{pageOf.Slug}");
        return await browser.PostAsync("/checkout/free", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["courseId"] = courseId.ToString(),
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
        }));
    }

    /// <summary>
    /// The page offers the one-post form to a signed-in student (the enrollment itself runs in a transaction, which the
    /// in-memory test site cannot run: FreeCoursesEnrollFromTheCoursePageTests covers it on SQLite).
    /// </summary>
    [Fact]
    public async Task AC17_1_AFreeCoursePage_OffersTheOnePostEnrollment()
    {
        var (free, _) = await SeedAsync();
        using var browser = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara", "سارة"), AppRoles.Student).InEnglish();

        var html = await browser.GetStringAsync($"/courses/{free.Slug}");

        Assert.Contains("action=\"/checkout/free\"", html, StringComparison.Ordinal);
        Assert.Contains($"name=\"courseId\" value=\"{free.Id}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"href=\"/checkout/{free.Id}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AC17_3_AnEnrolledStudent_GoesStraightToTheClassroom()
    {
        var (free, _) = await SeedAsync();
        var student = await site.CreateUserAsync("Sara", "سارة");
        await site.WithDbAsync(db =>
        {
            db.Enrollments.Add(new Enrollment(student, free.Id, "Sara", "سارة"));
            return db.SaveChangesAsync();
        });
        using var browser = site.BrowserWithAccountClaims(student, AppRoles.Student).InEnglish();

        var response = await PostFreeAsync(browser, free, free.Id);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains($"/student/classroom/{free.Slug}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AC17_2_APaidCourse_PostedToTheFreeAddress_GoesToCheckout()
    {
        var (free, paid) = await SeedAsync();
        using var browser = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara", "سارة"), AppRoles.Student).InEnglish();

        Assert.DoesNotContain("action=\"/checkout/free\"", await browser.GetStringAsync($"/courses/{paid.Slug}"), StringComparison.Ordinal);
        var response = await PostFreeAsync(browser, free, paid.Id);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/checkout/{paid.Id}", response.Headers.Location!.ToString());
    }
}
