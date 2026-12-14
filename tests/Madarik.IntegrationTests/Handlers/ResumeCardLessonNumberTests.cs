using Madarik.Application.Features.Student;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The student dashboard's "continue" card shows the lesson's place in the course (sections in order, then lessons):
/// the first lesson is 1, and a later one its position across sections.
/// </summary>
public sealed class ResumeCardLessonNumberTests
{
    private const string Student = "student";

    private sealed record Seeded(AppDbContext Db, Enrollment Enrollment, CourseLecture First, CourseLecture Fourth);

    private static async Task<Seeded> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Resume_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        // Added out of order on purpose: the number follows DisplayOrder, not insertion.
        var second = new CourseSection(course.Id, "S2", "ق2", 2);
        var first = new CourseSection(course.Id, "S1", "ق1", 1);
        var fourth = new CourseLecture(second.Id, "L4", "د4", "05:00", 2);
        var third = new CourseLecture(second.Id, "L3", "د3", "05:00", 1);
        var lessonTwo = new CourseLecture(first.Id, "L2", "د2", "05:00", 2);
        var lessonOne = new CourseLecture(first.Id, "L1", "د1", "05:00", 1);
        var enrollment = new Enrollment(Student, course.Id);
        db.AddRange(category, owner, course, second, first, fourth, third, lessonTwo, lessonOne, enrollment);
        await db.SaveChangesAsync();
        return new Seeded(db, enrollment, lessonOne, fourth);
    }

    private static async Task<SmartResumeCourseBannerDto?> ResumeAsync(AppDbContext db)
        => (await new GetStudentDashboardExtrasQueryHandler(db, TestUser.Student(Student))
            .Handle(new GetStudentDashboardExtrasQuery(), default)).SmartResume;

    private static async Task WatchAsync(Seeded s, CourseLecture lecture, DateTime? atUtc = null)
    {
        var completion = new LectureCompletion(s.Enrollment.Id, lecture.Id, 30);
        completion.StampCreated(atUtc ?? TestClock.NowUtc);
        s.Db.Add(completion);
        await s.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task TheFirstLesson_IsNumberOne()
    {
        var s = await SeedAsync();
        await WatchAsync(s, s.First);

        Assert.Equal(1, (await ResumeAsync(s.Db))!.LessonNumber);
    }

    [Fact]
    public async Task ALaterLesson_IsItsPlaceAcrossSections()
    {
        var s = await SeedAsync();
        await WatchAsync(s, s.Fourth);

        Assert.Equal(4, (await ResumeAsync(s.Db))!.LessonNumber);
    }

    // A deleted lesson's progress row is hidden with it (soft-delete filter), so the card never points at it with a
    // number 0: it goes back to the lesson watched before it, or is not shown at all.
    [Fact]
    public async Task ADeletedLesson_GivesWayToTheOneWatchedBefore_OrNoCard()
    {
        var s = await SeedAsync();
        await WatchAsync(s, s.Fourth);
        s.Fourth.MarkDeleted();
        await s.Db.SaveChangesAsync();

        Assert.Null(await ResumeAsync(s.Db));

        await WatchAsync(s, s.First, TestClock.NowUtc.AddMinutes(-5));
        var resume = await ResumeAsync(s.Db);

        Assert.Equal(s.First.Id, resume!.LectureId);
        Assert.Equal(1, resume.LessonNumber);
    }
}
