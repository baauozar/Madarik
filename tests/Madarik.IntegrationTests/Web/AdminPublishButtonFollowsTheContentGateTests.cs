using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A course without a section holding a lesson cannot be published, so the review page, the admin course table and the
/// dashboard review queue do not offer an active Publish for it: the button is switched off and the reason is written
/// next to it. A course with a lesson keeps the working Publish form.
/// </summary>
public sealed class AdminPublishButtonFollowsTheContentGateTests
{
    // No closing quote: on a ?culture= page the form action carries the culture too.
    private const string PublishForm = "action=\"/admin/courses/publish";

    private static async Task<(SignedInSite Site, Guid Empty, Guid WithLesson)> ArrangeAsync()
    {
        var site = new SignedInSite();
        var instructor = await site.CreateInstructorWithProfileAsync();
        Guid empty = default, withLesson = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category("Data", "بيانات", "gate-data");
            var bare = new Course("Bare draft", "مسودة فارغة", "bare-draft", "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id);
            var full = new Course("Full draft", "مسودة كاملة", "full-draft", "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id);
            var section = new CourseSection(full.Id, "S1", "ق1", 1);
            db.AddRange(category, bare, full, section, new CourseLecture(section.Id, "L1", "د1", "05:00", 1));
            await db.SaveChangesAsync();
            (empty, withLesson) = (bare.Id, full.Id);
        });
        return (site, empty, withLesson);
    }

    [Fact]
    public async Task TheReviewPage_SwitchesPublishOff_ForACourseWithoutLessons()
    {
        var (site, empty, withLesson) = await ArrangeAsync();
        await using var _ = site;
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var bare = await admin.GetStringAsync($"/admin/courses/{empty}/review?culture=en");
        Assert.DoesNotContain(PublishForm, bare, StringComparison.Ordinal);
        Assert.Contains("disabled aria-describedby=\"publish-reason\"", bare, StringComparison.Ordinal);
        Assert.Contains(Reason("SharedResource.en.resx"), WebUtility.HtmlDecode(bare), StringComparison.Ordinal);

        var full = await admin.GetStringAsync($"/admin/courses/{withLesson}/review?culture=en");
        Assert.Contains(PublishForm, full, StringComparison.Ordinal);
        Assert.DoesNotContain("publish-reason", full, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCourseTable_OffersPublish_OnlyForACourseWithLessons()
    {
        var (site, empty, withLesson) = await ArrangeAsync();
        await using var _ = site;
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var html = await admin.GetStringAsync("/admin/courses?culture=en");

        Assert.Contains($"aria-describedby=\"publish-reason-{empty}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"publish-reason-{withLesson}", html, StringComparison.Ordinal);
        // Exactly one Publish form: the course with a lesson.
        Assert.Single(Regex.Matches(html, Regex.Escape(PublishForm)));
    }

    [Theory]
    [InlineData("en", "SharedResource.en.resx")]
    [InlineData("ar", "SharedResource.ar.resx")]
    public async Task TheDashboardReviewQueue_ShowsTheReason_InsteadOfPublish_ForACourseWithoutLessons(string culture, string resx)
    {
        var (site, empty, withLesson) = await ArrangeAsync();
        await using var _ = site;
        // Submitting needs a lesson, but a course in review can lose its last one: put both straight into the queue.
        await site.WithDbAsync(async db =>
        {
            foreach (var course in await db.Courses.Where(c => c.Id == empty || c.Id == withLesson).ToListAsync())
                db.Entry(course).Property(c => c.Status).CurrentValue = CourseStatus.PendingReview;
            await db.SaveChangesAsync();
        });
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var html = await admin.GetStringAsync($"/admin?culture={culture}");

        // The bare course: its menu item is switched off and points at the one reason note, which is outside the popover.
        Assert.Contains($"disabled=\"\" class=\"menu__item\" aria-describedby=\"publish-reason-{empty}\"", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, $"id=\"publish-reason-{empty}\""));
        var note = Regex.Match(html, $"<p class=\"sub cell-actions__note\" id=\"publish-reason-{empty}\">([^<]+)</p>");
        Assert.True(note.Success, "the reason is a visible note in the row, not inside the closed menu");
        Assert.Equal(Reason(resx), WebUtility.HtmlDecode(note.Groups[1].Value));
        Assert.DoesNotContain($"publish-reason-{withLesson}", html, StringComparison.Ordinal);
        // Exactly one Publish form: the course with a lesson.
        Assert.Single(Regex.Matches(html, Regex.Escape(PublishForm)));
    }

    private static string Reason(string resx) => RepoPaths.LoadResx(resx).Single(e => e.Key == "Rev_PublishNeedsLessons").Value;
}
