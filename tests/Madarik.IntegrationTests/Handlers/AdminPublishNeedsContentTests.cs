using Madarik.Application.Common.Options;
using Madarik.Application.Features.Courses.Commands.ChangeStatus;
using Madarik.Application.Features.Courses.Queries.GetCourseForReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The admin's Publish (course table and review page) goes through the same content gate as the instructor's "submit for
/// review": a draft without a section holding a lesson is refused with a message in both languages, and the review page
/// and the course table know it beforehand (CanPublish) so the button can say why it is off.
/// </summary>
public sealed class AdminPublishNeedsContentTests
{
    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"PublishGate_{Guid.NewGuid():N}").Options);

    private static ChangeCourseStatusCommandHandler StatusHandler(AppDbContext db) => new(
        db, TestUser.Admin(), new RecordingAudit(), new CountingNotifications(), BlankUserDirectory.Instance,
        Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.test" }));

    private static async Task<Course> DraftAsync(AppDbContext db, bool withLesson)
    {
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id)
        { EditVersion = Guid.CreateVersion7() };
        db.AddRange(category, instructor, course);
        if (withLesson)
        {
            var section = new CourseSection(course.Id, "S1", "ق1", 1);
            db.AddRange(section, new CourseLecture(section.Id, "L1", "د1", "05:00", 1));
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return course;
    }

    [Fact]
    public async Task AdminPublishingADraftWithNoSections_IsRefused_InBothLanguages()
    {
        await using var db = NewDb();
        var course = await DraftAsync(db, withLesson: false);

        Assert.False((await new GetCourseForReviewQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForReviewQuery(course.Id), default)).CanPublish);
        var refused = await Assert.ThrowsAsync<BusinessRuleException>(async () => await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Published, null, course.EditVersion.ToByteArray()), default));

        Assert.False(string.IsNullOrWhiteSpace(refused.MessageAr));
        Assert.False(string.IsNullOrWhiteSpace(refused.MessageEn));
        db.ChangeTracker.Clear();
        Assert.Equal(CourseStatus.Draft, (await db.Courses.SingleAsync()).Status);
    }

    [Fact]
    public async Task AdminPublishingADraftWithALesson_Publishes()
    {
        await using var db = NewDb();
        var course = await DraftAsync(db, withLesson: true);

        Assert.True((await new GetCourseForReviewQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForReviewQuery(course.Id), default)).CanPublish);
        Assert.True(await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Published, null, course.EditVersion.ToByteArray()), default));

        db.ChangeTracker.Clear();
        Assert.Equal(CourseStatus.Published, (await db.Courses.SingleAsync()).Status);
    }
}
