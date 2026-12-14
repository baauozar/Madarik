// Decisions and announcements reach the people they concern: instructor applicants by email, enrolled students by email and a live notice.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Instructors.Announcements;
using Madarik.Application.Features.Instructors.Commands.ApproveApplication;
using Madarik.Application.Features.Instructors.Commands.RejectApplication;
using Madarik.Application.Features.Student;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class DecisionsReachThePeopleTheyConcernTests
{
    private static TestUser FakeUser(string userId, params string[] roles) => new(userId, roles) { Email = $"{userId}@test.local", DisplayName = "Test" };

    /// <summary>Every user's email is {id}@test.local; Sara chose Arabic.</summary>
    private sealed class Directory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(("Sara", "سارة"));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default)
            => Task.FromResult<bool?>(email.StartsWith("sara", StringComparison.Ordinal));
    }

    private sealed class Notices : IRealtimeNotificationService
    {
        public List<(string To, string En, string Ar)> Sent { get; } = [];
        public Task BroadcastToAdminsAsync(string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent.Add(("admins", messageEn, messageAr)); return Task.CompletedTask; }
        public Task NotifyUserAsync(string applicationUserId, string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent.Add((applicationUserId, messageEn, messageAr)); return Task.CompletedTask; }
        public Task NotifyUsersAsync(IReadOnlyList<string> applicationUserIds, string eventType, string messageEn, string messageAr, CancellationToken ct = default)
        {
            foreach (var id in applicationUserIds) Sent.Add((id, messageEn, messageAr));
            return Task.CompletedTask;
        }
    }

    private static readonly IOptions<AppOptions> Site = Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.example" });

    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Decisions_{Guid.NewGuid():N}").Options);

    private static InstructorApplication Application(string userId) =>
        new(userId, "Sara", "سارة", "Lecturer", "محاضرة", "Ten years of backend work.", "عشر سنوات في الخوادم.");

    [Fact]
    public async Task ApprovedApplicant_GetsAnEmailInTheirLanguage()
    {
        var db = NewDb();
        var application = Application("sara");
        db.InstructorApplications.Add(application);
        await db.SaveChangesAsync();

        await new ApproveInstructorApplicationCommandHandler(db, FakeUser("admin", AppRoles.Admin), new FakeRoles(), new Directory(), Site, TestClock.New(), new Notices())
            .Handle(new ApproveInstructorApplicationCommand(application.Id), CancellationToken.None);

        var email = await db.OutboxMessages.SingleAsync();
        Assert.Contains("sara@test.local", email.ContentJson);
        Assert.Contains("https://madarik.example/account/login", email.ContentJson);
        using var json = System.Text.Json.JsonDocument.Parse(email.ContentJson);
        Assert.Equal("قرار طلب التدريس", json.RootElement.GetProperty("Subject").GetString()); // Arabic, her saved language
    }

    [Fact]
    public async Task RejectedApplicant_GetsTheReason_AndCanApplyAgainOnlyOnce()
    {
        var db = NewDb();
        var application = Application("omar");
        db.InstructorApplications.Add(application);
        await db.SaveChangesAsync();

        await new RejectInstructorApplicationCommandHandler(db, FakeUser("admin", AppRoles.Admin), new Directory(), Site, TestClock.New(), new Notices())
            .Handle(new RejectInstructorApplicationCommand(application.Id, "Add a link to your published work."), CancellationToken.None);
        Assert.Contains("Add a link to your published work.", (await db.OutboxMessages.SingleAsync()).ContentJson);

        var student = FakeUser("omar", AppRoles.Student);
        var status = await new GetMyTeachingApplicationQueryHandler(db, student).Handle(new GetMyTeachingApplicationQuery(), CancellationToken.None);
        Assert.Equal(InstructorApplicationStatus.Rejected, status!.Status);
        Assert.Equal("Add a link to your published work.", status.RejectionReason);

        var reapply = new ReapplyToTeachCommandHandler(db, student, new Directory(), new Notices());
        var again = new ReapplyToTeachCommand("Lecturer", null, "Published two papers since.", null);
        await reapply.Handle(again, CancellationToken.None);
        await Assert.ThrowsAsync<BusinessRuleException>(() => reapply.Handle(again, CancellationToken.None).AsTask());

        Assert.Equal(1, await db.InstructorApplications.CountAsync(a => a.Status == InstructorApplicationStatus.Pending));
    }

    [Fact]
    public async Task Announcement_IsEmailedToEveryEnrolledStudent_AndSentLiveInBothLanguages()
    {
        var db = NewDb();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course, new Enrollment("sara", "Sara", course.Id), new Enrollment("omar", "Omar", course.Id));
        await db.SaveChangesAsync();

        var owner = FakeUser("inst", AppRoles.Instructor);
        var notices = new Notices();
        await new CreateCourseAnnouncementCommandHandler(db, owner, new ClassroomAccessService(db, owner), notices, new Directory(), Site)
            .Handle(new CreateCourseAnnouncementCommand(course.Id, "Live session on Friday", "We meet at 18:00.", false), CancellationToken.None);

        var emails = await db.OutboxMessages.Select(m => m.ContentJson).ToListAsync();
        Assert.Equal(2, emails.Count);
        Assert.Contains(emails, e => e.Contains("sara@test.local") && e.Contains("https://madarik.example/student/classroom/course"));
        Assert.Contains(emails, e => e.Contains("omar@test.local"));
        Assert.Equal(["omar", "sara"], notices.Sent.Select(n => n.To).Order());
        Assert.All(notices.Sent, n => Assert.Contains("دورة", n.Ar));
    }
}
