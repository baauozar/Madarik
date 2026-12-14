using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Completing a lesson saves the completion record, then the progress, the certificate and its email. On SQLite (real transactions): a failure in the second step
/// used to leave the lesson completed with no progress and no certificate.
/// </summary>
public sealed class LectureCompletionTransactionTests
{
    private const string StudentId = "student";

    private static TestUser Student() => new(StudentId, AppRoles.Student) { Email = "student@test.local", DisplayName = "Student" };

    /// <summary>Fails while preparing the certificate email, that is, after the completion record is saved.</summary>
    private sealed class DirectoryThatFailsOnCertificateEmail : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default) => throw new InvalidOperationException("Directory unavailable");
    }

    private static async Task<(Guid EnrollmentId, Guid LectureId)> SeedAsync(AppDbContext db)
    {
        db.Users.AddRange(
            new ApplicationUser { Id = StudentId, UserName = "student@test.local", Email = "student@test.local" },
            new ApplicationUser { Id = "instructor-id", UserName = "i@test.local", Email = "i@test.local" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", "live", 1, false);   // no readable duration: no watch evidence needed
        var enrollment = new Enrollment(StudentId, "Student", course.Id);
        db.AddRange(category, instructor, course, section, lecture, enrollment);
        await db.SaveChangesAsync();
        return (enrollment.Id, lecture.Id);
    }

    private static CompleteLectureCommandHandler Handler(AppDbContext db, IUserDirectory directory) => new(
        db, new ClassroomAccessService(db, Student()),
        new CourseCompletionService(db, directory, Options.Create(new AppOptions { PublicBaseUrl = "https://x.test" }), TestClock.New()));

    [Fact]
    public async Task CompletingALecture_SavesOnce_OrRollsBackTogether()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid enrollmentId, lectureId;
        int outboxBefore;
        await using (var db = database.NewContext())
        {
            (enrollmentId, lectureId) = await SeedAsync(db);
            outboxBefore = await db.OutboxMessages.CountAsync();
        }

        // The last lecture completes the course; preparing the certificate email fails after the completion row was written.
        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Handler(db, new DirectoryThatFailsOnCertificateEmail())
                    .Handle(new CompleteLectureCommand(StudentId, "", enrollmentId, lectureId, 0), default).AsTask());

        await using (var db = database.NewContext())
        {
            Assert.False(await db.LectureCompletions.AnyAsync());   // rolled back with the progress
            var enrollment = await db.Enrollments.SingleAsync();
            Assert.Equal(0, enrollment.ProgressPercentage);
            Assert.Null(enrollment.CertificateVerificationCode);
            Assert.Equal(outboxBefore, await db.OutboxMessages.CountAsync());
        }

        // A retry then succeeds as one unit: completion, progress, certificate and its email.
        await using (var db = database.NewContext())
        {
            var result = await Handler(db, new Directory()).Handle(new CompleteLectureCommand(StudentId, "", enrollmentId, lectureId, 0), default);
            Assert.True(result.CourseCompleted);
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(1, await db.LectureCompletions.CountAsync());
            var enrollment = await db.Enrollments.SingleAsync();
            Assert.Equal(100, enrollment.ProgressPercentage);
            Assert.NotNull(enrollment.CertificateVerificationCode);
            Assert.Equal(outboxBefore + 1, await db.OutboxMessages.CountAsync());
        }
    }

    private sealed class Directory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
    }
}
