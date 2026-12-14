using System.Text.RegularExpressions;
using Madarik.Application.Features.Courses.Commands.SetPopular;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// "Featured" could be chosen only when the admin created a course: a course an instructor made could never be
/// featured later. The admin course table now toggles it; nobody else can.
/// </summary>
public sealed class AdminCanFeatureExistingCoursesTests
{
    private static async Task<(AppDbContext Db, Guid CourseId)> ArrangeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Popular_{Guid.NewGuid():N}").Options);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid());
        db.Add(course);
        await db.SaveChangesAsync();
        return (db, course.Id);
    }

    [Fact]
    public async Task TheAdmin_FeaturesAndUnfeaturesACourse()
    {
        var (db, id) = await ArrangeAsync();
        var handler = new SetCoursePopularCommandHandler(db, TestUser.Admin());

        Assert.True(await handler.Handle(new SetCoursePopularCommand(id, true), default));
        Assert.True((await db.Courses.AsNoTracking().SingleAsync()).IsPopular);
        Assert.False(await handler.Handle(new SetCoursePopularCommand(id, true), default));   // no change, no cache clear

        Assert.True(await handler.Handle(new SetCoursePopularCommand(id, false), default));
        Assert.False((await db.Courses.AsNoTracking().SingleAsync()).IsPopular);
    }

    [Fact]
    public async Task AnInstructor_CannotFeatureACourse()
    {
        var (db, id) = await ArrangeAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await new SetCoursePopularCommandHandler(db, TestUser.Instructor("inst")).Handle(new SetCoursePopularCommand(id, true), default));
        Assert.False((await db.Courses.AsNoTracking().SingleAsync()).IsPopular);
    }

    [Fact]
    public async Task TheAdminCourseTable_OffersTheToggle_ForAnInstructorsCourse()
    {
        await using var site = new SignedInSite();
        var instructor = await site.CreateInstructorWithProfileAsync();
        Guid courseId = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category("Data", "بيانات", "feature-data");
            var course = new Course("Made by an instructor", "دورة مدرّس", "made-by-an-instructor", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, course);
            await db.SaveChangesAsync();
            courseId = course.Id;
        });
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var html = await admin.GetStringAsync("/admin/courses");

        // One form per row posts the course and the new state to the toggle (not featured yet: it offers "feature").
        var toggle = Regex.Match(html, "<form[^>]*action=\"/admin/courses/popular\"[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(toggle.Success, "no feature toggle in the admin course table");
        Assert.Contains($"name=\"courseId\" value=\"{courseId}\"", toggle.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("name=\"isPopular\" value=\"true\"", toggle.Groups[1].Value, StringComparison.Ordinal);
        Assert.Contains("name=\"__RequestVerificationToken\"", toggle.Groups[1].Value, StringComparison.Ordinal);
    }
}
