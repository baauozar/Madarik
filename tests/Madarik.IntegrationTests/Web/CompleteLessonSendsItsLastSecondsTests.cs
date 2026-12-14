using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// "Complete lesson" did nothing on the first click: the script held the form back, sent a heartbeat, then re-sent the
/// form with requestSubmit(), and the browser sometimes dropped that second submit. The form now goes at once and
/// carries the seconds watched since the last heartbeat; the server records them (same real-time cap) before it checks
/// the 80%.
/// </summary>
public sealed class CompleteLessonSendsItsLastSecondsTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private async Task<(string StudentId, Guid EnrollmentId, Guid LectureId, string Slug)> SeedAsync()
    {
        var instructor = await site.CreateInstructorWithProfileAsync();
        var student = await site.CreateUserAsync("Student", "طالب");
        var slug = $"short-{Guid.NewGuid():N}";
        Guid enrollmentId = default, lectureId = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Short course", "دورة قصيرة", slug, "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 1, CourseStatus.Published);
            var section = new CourseSection(course.Id, "Section", "قسم", 1);
            var first = new CourseLecture(section.Id, "Thirty seconds", "ثلاثون ثانية", "0:30", 1);
            var second = new CourseLecture(section.Id, "Next", "التالي", "0:30", 2);
            var enrollment = new Enrollment(student, course.Id, "Student", "طالب");
            db.AddRange(category, course, section, first, second, enrollment);
            await db.SaveChangesAsync();
            (enrollmentId, lectureId) = (enrollment.Id, first.Id);
        });
        return (student, enrollmentId, lectureId, slug);
    }

    private static Dictionary<string, string> Form(string page, Guid enrollmentId, Guid lectureId, string slug, int pending) => new()
    {
        ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
        ["enrollmentId"] = enrollmentId.ToString(),
        ["courseLectureId"] = lectureId.ToString(),
        ["courseSlug"] = slug,
        ["lastWatchedSecond"] = "30",
        ["playerDurationSeconds"] = "30",
        ["pendingPlayedSeconds"] = pending.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    [Fact]
    public async Task TheSecondsInTheForm_CountBeforeThe80PercentCheck()
    {
        var (student, enrollmentId, lectureId, slug) = await SeedAsync();
        using var browser = site.Browser(student, AppRoles.Student);
        var page = await browser.GetStringAsync($"/student/classroom/{slug}/{lectureId}");
        Assert.Contains("name=\"pendingPlayedSeconds\"", page, StringComparison.Ordinal);

        await browser.PostAsync("/student/classroom/complete-lecture", new FormUrlEncodedContent(Form(page, enrollmentId, lectureId, slug, 30)));

        await site.WithDbAsync(async db =>
            Assert.True(await db.LectureCompletions.AnyAsync(c => c.EnrollmentId == enrollmentId && c.CourseLectureId == lectureId)));
    }

    [Fact]
    public async Task WithoutWatching_TheLessonStaysOpen()
    {
        var (student, enrollmentId, lectureId, slug) = await SeedAsync();
        using var browser = site.Browser(student, AppRoles.Student);
        var page = await browser.GetStringAsync($"/student/classroom/{slug}/{lectureId}");

        await browser.PostAsync("/student/classroom/complete-lecture", new FormUrlEncodedContent(Form(page, enrollmentId, lectureId, slug, 0)));

        await site.WithDbAsync(async db =>
            Assert.False(await db.LectureCompletions.AnyAsync(c => c.EnrollmentId == enrollmentId)));
    }

    /// <summary>
    /// The heartbeat answers with the seconds on record: the page's bar and the "complete" button follow the server's count.
    /// The browser used to keep its own sum, and the seconds of a beat still in flight dropped out of it, so the button
    /// locked again at the end of a fully watched video.
    /// </summary>
    [Fact]
    public async Task TheHeartbeat_AnswersWithTheSecondsOnRecord()
    {
        var (student, enrollmentId, lectureId, slug) = await SeedAsync();
        using var browser = site.Browser(student, AppRoles.Student);
        var page = await browser.GetStringAsync($"/student/classroom/{slug}/{lectureId}");

        var beat = await browser.PostAsync("/student/classroom/heartbeat", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["enrollmentId"] = enrollmentId.ToString(),
            ["courseLectureId"] = lectureId.ToString(),
            ["positionSeconds"] = "20",
            ["playedSeconds"] = "20",
        }));

        beat.EnsureSuccessStatusCode();
        using var body = System.Text.Json.JsonDocument.Parse(await beat.Content.ReadAsStringAsync());
        Assert.Equal(20, body.RootElement.GetProperty("played").GetInt32());
    }

    /// <summary>A lesson opened in English stays English after a form: the redirect carries ?culture= on.</summary>
    [Fact]
    public async Task APostFromAnEnglishPage_RedirectsBackInEnglish()
    {
        var (student, enrollmentId, lectureId, slug) = await SeedAsync();
        using var browser = site.Browser(student, AppRoles.Student);
        var page = await browser.GetStringAsync($"/student/classroom/{slug}/{lectureId}?culture=en");

        var posted = await browser.PostAsync("/student/classroom/complete-lecture?culture=en",
            new FormUrlEncodedContent(Form(page, enrollmentId, lectureId, slug, 0)));

        Assert.Equal(System.Net.HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Contains("culture=en", posted.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}
