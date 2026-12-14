using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The classroom syllabus shows which lessons are finished, each section's own "2 / 4" and the course's "3 of 10
/// lessons", all from the student's own completions.
/// </summary>
public sealed class ClassroomSyllabusProgressTests
{
    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Syllabus_{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task TheSyllabus_MarksFinishedLessons_AndCountsThemPerSectionAndForTheCourse()
    {
        await using var db = NewDb();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var first = new CourseSection(course.Id, "S1", "ق1", 1);
        var second = new CourseSection(course.Id, "S2", "ق2", 2);
        var l1 = new CourseLecture(first.Id, "L1", "د1", "05:00", 1);
        var l2 = new CourseLecture(first.Id, "L2", "د2", "05:00", 2);
        var l3 = new CourseLecture(second.Id, "L3", "د3", "05:00", 1);
        var mine = new Enrollment("student", course.Id, "Student", "طالب");
        var someoneElse = new Enrollment("other", course.Id, "Other", "آخر");
        db.AddRange(category, instructor, course, first, second, l1, l2, l3, mine, someoneElse,
            new LectureCompletion(mine.Id, l1.Id),
            new LectureCompletion(mine.Id, l3.Id),
            new LectureCompletion(someoneElse.Id, l2.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var view = await new GetClassroomQueryHandler(db, new ClassroomAccessService(db, TestUser.Student("student")),
                Options.Create(new ClassroomOptions()), TestClock.New())
            .Handle(new GetClassroomQuery("student", "course"), default);

        var lessons = view.Sections.SelectMany(s => s.Lectures).ToDictionary(l => l.TitleEn, l => l.IsCompleted);
        Assert.Equal(new Dictionary<string, bool> { ["L1"] = true, ["L2"] = false, ["L3"] = true }, lessons);
        Assert.Equal([(1, 2), (1, 1)], view.Sections.Select(s => (s.CompletedLecturesCount, s.TotalLecturesCount)));
        Assert.Equal((2, 3), (view.CompletedLecturesCount, view.TotalLecturesCount));
    }
}
