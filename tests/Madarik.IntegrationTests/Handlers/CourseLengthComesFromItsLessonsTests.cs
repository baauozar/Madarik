using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// "Total minutes" was typed on the course form while every lesson had a duration, so the card, the course page, the
/// builder header and the JSON-LD could each show a different length. The course length is now the lessons' sum,
/// recomputed by every lesson change, and an instructor's change still sends a published course back to review.
/// </summary>
public sealed class CourseLengthComesFromItsLessonsTests
{
    private const string Owner = "owner";

    private static async Task<(AppDbContext Db, Course Course, CourseSection Section, CourseLecture Lesson)> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Length_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, Owner);
        // A typed 600 from the old form: the first lesson change replaces it.
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 600, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lesson = new CourseLecture(section.Id, "One", "واحد", "10:30", 1);
        db.AddRange(category, owner, course, section, lesson);
        await db.SaveChangesAsync();
        return (db, course, section, lesson);
    }

    private static async Task<int> MinutesAsync(AppDbContext db, Guid courseId)
        => (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseId)).TotalDurationMinutes;

    [Fact]
    public async Task AddingEditingAndDeletingLessons_KeepsTheLengthTheSumOfTheLessons()
    {
        var (db, course, section, lesson) = await SeedAsync();
        var owner = TestUser.Instructor(Owner);

        var added = await new CreateCourseLectureCommandHandler(db, owner, TestCompletion.For(db))
            .Handle(new CreateCourseLectureCommand(section.Id, "Two", "اثنان", "60:00", false, 0), default);
        Assert.Equal(70, await MinutesAsync(db, course.Id));   // 10:30 + 60:00, rounded down

        await new UpdateCourseLectureCommandHandler(db, owner)
            .Handle(new UpdateCourseLectureCommand(course.Id, lesson.Id, "One", "واحد", "20:00", null, false, null), default);
        Assert.Equal(80, await MinutesAsync(db, course.Id));

        await new DeleteCourseLectureCommandHandler(db, owner, TestCompletion.For(db)).Handle(new DeleteCourseLectureCommand(added), default);
        Assert.Equal(20, await MinutesAsync(db, course.Id));

        await new DeleteCourseSectionCommandHandler(db, owner, TestCompletion.For(db)).Handle(new DeleteCourseSectionCommand(section.Id), default);
        Assert.Equal(0, await MinutesAsync(db, course.Id));

        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
    }

    [Fact]
    public void TheLength_IsAComputedCounter_SoAnOpenCourseFormIsNotMadeStale()
        => Assert.NotNull(typeof(Course).GetProperty(nameof(Course.TotalDurationMinutes))!
            .GetCustomAttributes(typeof(Madarik.Domain.Common.DenormalizedCounterAttribute), false).SingleOrDefault());

    [Theory]
    [InlineData(new[] { "5:00", "5:59" }, 10)]
    [InlineData(new[] { "1:00:00", "bad", "" }, 60)]
    public void Minutes_AreTheSumRoundedDown(string[] durations, int expected)
        => Assert.Equal(expected, Course.MinutesFromLessons(durations));
}
