using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Recalculating progress after a curriculum change used to count completions of deleted lessons and round up,
/// so certificates were issued to students who had not finished.
/// </summary>
public sealed class ProgressRecalculationTests
{
    private static TestUser AdminUser() => new("admin-id", AppRoles.Admin) { Email = "admin@test.local", DisplayName = "Admin" };

    [Fact]
    public void RecalculateProgress_RoundsDown_So199Of200IsNotACertificate()
    {
        var enrollment = new Enrollment("student", Guid.NewGuid());
        enrollment.RecalculateProgress(200, 199, TestClock.NowUtc);

        Assert.Equal(99, enrollment.ProgressPercentage);
        Assert.False(enrollment.IsCompleted);
    }

    [Fact]
    public async Task CurriculumChange_IgnoresCompletionsOfDeletedLectures()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Progress_{Guid.NewGuid():N}").Options);

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "owner-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        db.AddRange(course, section);
        var lectures = Enumerable.Range(1, 10).Select(i => new CourseLecture(section.Id, $"L{i}", $"د{i}", "05:00", i, false)).ToList();
        db.AddRange(lectures);
        var enrollment = new Enrollment("student", course.Id);
        db.Add(enrollment);
        // completed L1..L9
        db.AddRange(lectures.Take(9).Select(l => new LectureCompletion(enrollment.Id, l.Id)));
        await db.SaveChangesAsync();

        // soft delete of L1 (as the interceptor does in production), then add a lesson, which recalculates.
        lectures[0].IsDeleted = true;
        await db.SaveChangesAsync();
        await new CreateCourseLectureCommandHandler(db, AdminUser(), TestCompletion.For(db))
            .Handle(new CreateCourseLectureCommand(section.Id, "L11", "د11", "05:00", false, 11), CancellationToken.None);

        var saved = await db.Enrollments.AsNoTracking().SingleAsync();
        // live lessons: L2..L11 = 10, of which L2..L9 = 8 are completed.
        Assert.Equal(80, saved.ProgressPercentage);
        Assert.False(saved.IsCompleted);
    }

    [Fact]
    public async Task CurriculumChange_ThatCompletesTheCourse_QueuesTheCertificateEmail()
    {
        // the recalculation used to issue the certificate without an email.
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Progress_{Guid.NewGuid():N}").Options);

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "owner-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var done = new CourseLecture(section.Id, "L1", "د1", "05:00", 1, false);
        var left = new CourseLecture(section.Id, "L2", "د2", "05:00", 2, false);
        var enrollment = new Enrollment("student", course.Id);
        db.AddRange(course, section, done, left, enrollment, new LectureCompletion(enrollment.Id, done.Id));
        await db.SaveChangesAsync();

        await new DeleteCourseLectureCommandHandler(db, AdminUser(), TestCompletion.For(db))
            .Handle(new DeleteCourseLectureCommand(left.Id), CancellationToken.None);

        var saved = await db.Enrollments.AsNoTracking().SingleAsync();
        Assert.True(saved.IsCompleted);
        var email = Assert.Single(await db.OutboxMessages.AsNoTracking().ToListAsync());
        Assert.Contains("student@test.local", email.ContentJson);
        Assert.Contains($"https://x.test/verify/{saved.CertificateVerificationCode}", email.ContentJson);
    }
}
