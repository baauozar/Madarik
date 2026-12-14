using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Arabic pages and mail showed the student's English name: Enrollment exposed two unmapped English-only aliases
/// (StudentFullName, StudentName) that the dashboard, the instructor's student list and the certificate email read.
/// The aliases are gone; both stored names travel and the page or mail picks its language.
/// </summary>
public sealed class StudentNamesFollowTheLanguageTests
{
    private const string StudentId = "student-id";

    [Fact]
    public void Enrollment_HasNoEnglishOnlyNameAliases()
    {
        Assert.Null(typeof(Enrollment).GetProperty("StudentFullName"));
        Assert.Null(typeof(Enrollment).GetProperty("StudentName"));
    }

    private sealed class ArabicReader : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default) => Task.FromResult<bool?>(true);
    }

    private static async Task<(Guid EnrollmentId, Guid LectureId)> SeedAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        db.Users.AddRange(
            new ApplicationUser { Id = StudentId, UserName = "s@test.local", Email = "s@test.local", FullNameEn = "Sara Ali", FullNameAr = "سارة علي" },
            new ApplicationUser { Id = "instructor-id", UserName = "i@test.local", Email = "i@test.local" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", "live", 1, false);
        var enrollment = new Enrollment(StudentId, course.Id, "Sara Ali", "سارة علي");
        db.AddRange(category, instructor, course, section, lecture, enrollment);
        await db.SaveChangesAsync();
        return (enrollment.Id, lecture.Id);
    }

    [Fact]
    public async Task TheCertificateEmail_ToAnArabicReader_UsesTheArabicName()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (enrollmentId, lectureId) = await SeedAsync(database);

        await using (var db = database.NewContext())
        {
            var student = new TestUser(StudentId, AppRoles.Student) { Email = "s@test.local", DisplayName = "Sara Ali" };
            var completion = new CourseCompletionService(db, new ArabicReader(), Options.Create(new AppOptions { PublicBaseUrl = "https://x.test" }), TestClock.New());
            var result = await new CompleteLectureCommandHandler(db, new ClassroomAccessService(db, student), completion)
                .Handle(new CompleteLectureCommand(StudentId, "", enrollmentId, lectureId, 0), default);
            Assert.True(result.CourseCompleted);
        }

        await using var check = database.NewContext();
        // The template HTML-encodes the name, and the JSON escapes it: decode both before reading.
        var mail = System.Net.WebUtility.HtmlDecode(Regex.Unescape(Assert.Single(await check.OutboxMessages.ToListAsync()).ContentJson));
        Assert.Contains("سارة علي", mail, StringComparison.Ordinal);
        Assert.DoesNotContain("Sara Ali", mail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStudentDashboard_CarriesBothNames()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database);
        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();

        var dashboard = await new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New())
            .GetStudentDashboardAsync(StudentId);

        Assert.Equal(("Sara Ali", "سارة علي"), (dashboard.StudentNameEn, dashboard.StudentNameAr));
        var item = Assert.Single(dashboard.MyEnrollments);
        Assert.Equal(("Sara Ali", "سارة علي"), (item.StudentNameEn, item.StudentNameAr));
    }
}
