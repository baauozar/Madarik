using System.Reflection;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Account;
using Madarik.Application.Features.Student;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Account deletion (the right to erasure, students only, and certificates are revoked), email change, and preferred email language.
/// </summary>
public sealed class AccountSelfServiceTests
{
    private const string StudentId = "student-1";
    private const string StudentEmail = "Sara@Example.com";
    private const string StudentName = "Sara Haddad";
    private const string OldAddress = "old-address@mail.org";

    private static TestUser User(string id, string? email = StudentEmail) => new(id, AppRoles.Student) { Email = email, DisplayName = StudentName };

    private sealed class Accounts : IIdentityAccountAdminService
    {
        public HashSet<string> Roles { get; } = [AppRoles.Student];
        public List<string> Deleted { get; } = [];
        public bool FailDelete { get; set; }

        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(userId == StudentId && Deleted.Count == 0 ? new(StudentId, StudentEmail, StudentName, "سارة") : null);
        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default) => Task.FromResult(Roles.Contains(role));
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default)
        {
            if (FailDelete) return Task.FromResult(false);
            Deleted.Add(userId);
            return Task.FromResult(true);
        }
    }

    /// <summary>Roles from the fake; anonymization from the real service.</summary>
    private sealed class RealAnonymize(IIdentityAccountAdminService real) : IIdentityAccountAdminService
    {
        private readonly Accounts _roles = new();
        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default) => _roles.FindAsync(userId, ct);
        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default) => _roles.IsInRoleAsync(userId, role, ct);
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => real.AnonymizeAsync(userId, ct);
    }

    private sealed class Sessions : IActiveUserSessionTracker
    {
        public List<string> Removed { get; } = [];
        public void RecordActivity(string userId, string userEmail, string roleBadge, string ipAddress, string path, string userAgent) { }
        public IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30) => [];
        public void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null)
        {
            Assert.Equal(SessionEndReason.Deleted, reason);
            Assert.Equal(TestClock.Start, cutoffUtc);
            Removed.Add(userId);
        }
        public SessionCutoff? GetCutoff(string userId) => null;
    }

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Self_{Guid.NewGuid():N}").Options);

    private sealed record Seeded(Enrollment Enrollment, Course Course, string CertificateCode);

    /// <summary>A student who completed a course and left a trace in every table, with her email in the audit fields as the interceptor writes it.</summary>
    private static async Task<Seeded> SeedStudentAsync(AppDbContext db)
    {
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", "05:00", 1);
        var quiz = new CourseQuiz(section.Id, "Q", "ا", 70);
        var enrollment = new Enrollment(StudentId, StudentName, course.Id);
        enrollment.MarkCompleted(TestClock.NowUtc);
        var question = new LectureQuestion(lecture.Id, StudentId, StudentName, 10, "Why?");
        var post = new BlogPost("P", "م", "p", "e", "م", "<p>x</p>", "<p>x</p>", "/c.jpg", category.Id, "Author");

        db.Users.AddRange(
            new Madarik.Infrastructure.Identity.ApplicationUser
            {
                Id = StudentId,
                Email = StudentEmail,
                UserName = StudentEmail,
                NormalizedEmail = StudentEmail.ToUpperInvariant(),
                NormalizedUserName = StudentEmail.ToUpperInvariant(),
                FullNameEn = StudentName,
                FullNameAr = "سارة",
                PhoneNumber = "+966500000000",
                PasswordHash = "hash",
                SecurityStamp = "stamp"
            },
            new Madarik.Infrastructure.Identity.ApplicationUser { Id = "instructor-id", Email = "i@test", UserName = "i@test" });
        db.AddRange(category, instructor, course, section, lecture, quiz, enrollment, question, post);
        db.AddRange(
            new Order(StudentId, course.Id, 10m, StudentEmail),
            new StudentLectureNote(lecture.Id, StudentId, 12, "my private note"),
            new QuizAttempt(quiz.Id, StudentId, 90, true, TestClock.NowUtc),
            new ProjectSubmission(enrollment.Id, StudentId, StudentName, "https://github.com/sara/capstone", "notes"),
            new LectureAnswer(question.Id, StudentId, StudentName, false, "Because."),
            new CourseChatRoomMessage(course.Id, StudentId, StudentName, "hello", false),
            new CourseReview(course.Id, StudentName, "/a.jpg", "Great", 5, StudentId),
            new BlogComment(post.Id, StudentName, StudentEmail.ToLowerInvariant(), "Nice post"),
            new ContactMessage(StudentName, "+966500000000", StudentEmail, "Help", "Call me"),
            new LectureCompletion(enrollment.Id, lecture.Id, 300),
            new SavedCourse(StudentId, course.Id),
            new StudyGoal(StudentId, 5),
            new UserNotice(StudentId, "QuestionAnswered", "Sara, your instructor answered.", "سارة، أجاب المدرّس.", "/student/dashboard", null),
            new ContentReport(ReportTarget.LoungeMessage, Guid.NewGuid(), course.Id, StudentId, ReportReason.Spam, "Sara Haddad thinks this is spam"),
            new AdminAuditLog(StudentId, StudentEmail, "Login.Success", "User", StudentId, "Signed in", "10.0.0.7"),
            new AdminAuditLog("admin-id", "admin@test", "LockUserAccount", "User", StudentId, $"Locked account {StudentEmail}"));
        // A message sent while signed in from an address she has since changed (found only by the account), the staff reply
        // to that old address (found only through the message) and a staff email to her current address.
        var studentMessage = ContactMessage.FromStudent(StudentId, StudentName, OldAddress, "Refund", "Sara Haddad asks for a refund",
            ContactMessageTopic.Refund, null);
        db.AddRange(
            studentMessage,
            new OfficialEmail("admin-id", OldAddress, "Re: Refund", "Dear Sara Haddad, done.", MailLanguage.English,
                MailDirection.LeftToRight, OutboxPriority.Normal, false, Guid.NewGuid(), studentMessage.Id, null),
            new OfficialEmail("admin-id", StudentEmail, "Your account, Sara", "Dear Sara Haddad.", MailLanguage.English,
                MailDirection.LeftToRight, OutboxPriority.Normal, false, Guid.NewGuid(), null, null));
        await db.SaveChangesAsync();

        // Only rows the student writes; the course, category and post belong to staff.
        foreach (var entry in db.ChangeTracker.Entries<AuditableEntity>()
                     .Where(e => e.Entity is not (Category or InstructorProfile or Course or CourseSection or CourseLecture or CourseQuiz or BlogPost or OfficialEmail)))
            entry.Entity.CreatedBy = StudentEmail;
        await db.SaveChangesAsync();

        return new Seeded(enrollment, course, enrollment.CertificateVerificationCode!);
    }

    private static DeleteMyAccountCommandHandler Handler(AppDbContext db, Accounts accounts, Sessions sessions, NoLiveSessions? live = null,
        RecordingCertificatePdfs? certificates = null)
        => new(db, User(StudentId), accounts, sessions, live ?? new NoLiveSessions(), certificates ?? new RecordingCertificatePdfs(), TestClock.New());

    /// <summary>No text in any domain table (including soft-deleted rows) holds the student's email, name, id or number.</summary>
    private static async Task<List<string>> FindTracesAsync(AppDbContext db, params string[] needles)
    {
        var hits = new List<string>();
        var set = typeof(AccountSelfServiceTests).GetMethod(nameof(LoadAll), BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var type in db.Model.GetEntityTypes().Select(t => t.ClrType)
                     .Where(t => t.Namespace == typeof(Enrollment).Namespace && typeof(BaseEntity).IsAssignableFrom(t)).Distinct())
        {
            var rows = await (Task<List<object>>)set.MakeGenericMethod(type).Invoke(null, [db])!;
            foreach (var row in rows)
                foreach (var prop in type.GetProperties().Where(p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0))
                    if (prop.GetValue(row) is string value && needles.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase)))
                        hits.Add($"{type.Name}.{prop.Name} = {value}");
        }
        return hits;
    }

    private static async Task<List<object>> LoadAll<T>(AppDbContext db) where T : class
        => (await db.Set<T>().IgnoreQueryFilters().AsNoTracking().ToListAsync()).Cast<object>().ToList();

    [Fact]
    public async Task DeleteMyAccount_ErasesEveryTraceOfTheStudent_AndDeletesTheIdentity()
    {
        await using var db = NewDb();
        var seeded = await SeedStudentAsync(db);
        var accounts = new Accounts();
        var sessions = new Sessions();
        var live = new NoLiveSessions();

        var outcome = await Handler(db, accounts, sessions, live).Handle(new DeleteMyAccountCommand(), default);

        Assert.Equal(DeleteMyAccountOutcome.Done, outcome.Outcome);
        Assert.Equal([StudentId], accounts.Deleted);
        Assert.Equal([StudentId], sessions.Removed);
        Assert.Equal([StudentId], live.Ended);
        Assert.Empty(await FindTracesAsync(db, StudentEmail, StudentName, "Sara", "Haddad", "+966500000000", "10.0.0.7", OldAddress));
    }

    [Fact]
    public async Task AC19_6_TheDataExport_ListsTheStudentsMessagesAndTheStaffReplies()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        db.Add(ContactMessage.FromStudent("someone-else", "Other", "other@mail.org", "Mine", "Not Sara's message at all",
            ContactMessageTopic.Other, null));
        await db.SaveChangesAsync();

        var export = await new GetMyLearningDataExportQueryHandler(db, User(StudentId)).Handle(new GetMyLearningDataExportQuery(), default);

        var message = Assert.Single(export.Messages);
        Assert.Equal("Sara Haddad asks for a refund", message.Message);
        Assert.Equal(["Re: Refund", "Your account, Sara"], export.StaffEmails.Select(e => e.Subject).Order());
    }

    /// <summary>
    /// The private lists (saved courses, study goal, notice inbox) are deleted with the account; a report the student filed stays for the
    /// moderators' count, without her note.
    /// </summary>
    [Fact]
    public async Task AC11_5_AC12_4_AC15_5_DeleteMyAccount_DeletesSavedCoursesGoalAndNotices_AndKeepsReportsWithoutTheNote()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);

        await Handler(db, new Accounts(), new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        Assert.Empty(await db.SavedCourses.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await db.StudyGoals.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await db.UserNotices.IgnoreQueryFilters().ToListAsync());
        var report = Assert.Single(await db.ContentReports.IgnoreQueryFilters().ToListAsync());
        Assert.Null(report.Note);
        Assert.Equal(ReportStatus.Open, report.Status);
    }

    [Fact]
    public async Task AC11_5_AC12_4_AC15_5_TheDataExport_ListsSavedCoursesGoalNoticesAndReports()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);

        var export = await new GetMyLearningDataExportQueryHandler(db, User(StudentId)).Handle(new GetMyLearningDataExportQuery(), default);

        Assert.Single(export.SavedCourses);
        Assert.Equal(5, export.WeeklyGoalDays);
        Assert.Equal("QuestionAnswered", Assert.Single(export.Notices).Kind);
        Assert.Equal("Spam", Assert.Single(export.ReportsFiled).Reason);
    }

    /// <summary>
    /// Erasure finds the account's own mail by its exact recipient (the bodies are encrypted, so they cannot be searched),
    /// and the activity log by the whole address: "jsmith@" or "@example.com.au" belong to someone else.
    /// </summary>
    [Fact]
    public async Task DeleteMyAccount_RemovesOnlyMailAndLogsOfThisExactAddress()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        var other = "j" + StudentEmail.ToLowerInvariant();   // jsara@example.com
        db.OutboxMessages.AddRange(
            EmailTemplates.BuildEmailConfirmation(StudentEmail, StudentName, Base, false),
            EmailTemplates.BuildEmailConfirmation(other, "Someone", Base, false),
            EmailTemplates.BuildEmailConfirmation(StudentEmail + ".au", "Someone", Base, false));
        db.AdminAuditLogs.AddRange(
            new AdminAuditLog("admin-id", "admin@test", "LockUserAccount", "User", "someone", $"Locked account {other}"),
            new AdminAuditLog("admin-id", "admin@test", "LockUserAccount", "User", "someone-else", $"Locked account {StudentEmail}.au."));
        await db.SaveChangesAsync();

        await Handler(db, new Accounts(), new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        var left = await db.OutboxMessages.AsNoTracking().Select(m => m.Recipient).ToListAsync();
        Assert.Equal([other, StudentEmail.ToLowerInvariant() + ".au"], left.Order());
        var logs = await db.AdminAuditLogs.IgnoreQueryFilters().AsNoTracking().Select(l => l.Details).ToListAsync();
        Assert.Contains($"Locked account {other}", logs);
        Assert.Contains($"Locked account {StudentEmail}.au.", logs);
    }

    /// <summary>
    /// The outbox rows of staff emails carry the recipient and the rendered body: the one sent to her current address and
    /// the reply sent to an address she has since changed (found through its record) both go; another person's stays.
    /// </summary>
    [Fact]
    public async Task DeleteMyAccount_DeletesTheOutboxRowsOfStaffEmails_EvenToAnOlderAddress()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        var message = await db.ContactMessages.SingleAsync(m => m.SenderUserId == StudentId);
        var toOld = EmailTemplates.BuildOfficialEmail(OldAddress, "Re: Refund", "Dear Sara Haddad, done.", MailLanguage.English,
            MailDirection.LeftToRight, Base, OutboxPriority.Normal);
        var toCurrent = EmailTemplates.BuildOfficialEmail(StudentEmail, "Your account", "Dear Sara Haddad.", MailLanguage.English,
            MailDirection.LeftToRight, Base, OutboxPriority.Normal);
        var toSomeoneElse = EmailTemplates.BuildOfficialEmail("other@mail.org", "Hello", "Dear Omar.", MailLanguage.English,
            MailDirection.LeftToRight, Base, OutboxPriority.Normal);
        db.OutboxMessages.AddRange(toOld, toCurrent, toSomeoneElse);
        db.OfficialEmails.AddRange(
            new OfficialEmail("admin-id", OldAddress, "Re: Refund", "Done.", MailLanguage.English, MailDirection.LeftToRight,
                OutboxPriority.Normal, false, Guid.NewGuid(), message.Id, toOld.Id),
            new OfficialEmail("admin-id", StudentEmail, "Your account", "Hi.", MailLanguage.English, MailDirection.LeftToRight,
                OutboxPriority.Normal, false, Guid.NewGuid(), null, toCurrent.Id),
            new OfficialEmail("admin-id", "other@mail.org", "Hello", "Hi.", MailLanguage.English, MailDirection.LeftToRight,
                OutboxPriority.Normal, false, Guid.NewGuid(), null, toSomeoneElse.Id));
        await db.SaveChangesAsync();

        await Handler(db, new Accounts(), new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        var left = await db.OutboxMessages.AsNoTracking().Select(m => m.Id).ToListAsync();
        Assert.Equal([toSomeoneElse.Id], left);
    }

    [Fact]
    public async Task AccountDeletion_RemovesTheCachedPdf()
    {
        await using var db = NewDb();
        var seeded = await SeedStudentAsync(db);
        var certificates = new RecordingCertificatePdfs();

        await Handler(db, new Accounts(), new Sessions(), certificates: certificates).Handle(new DeleteMyAccountCommand(), default);

        Assert.Equal([seeded.CertificateCode], certificates.Removed);
    }

    [Fact]
    public async Task AccountDeletion_ThatFails_KeepsTheCachedPdf()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        var certificates = new RecordingCertificatePdfs();

        await Handler(db, new Accounts { FailDelete = true }, new Sessions(), certificates: certificates).Handle(new DeleteMyAccountCommand(), default);

        Assert.Empty(certificates.Removed);
    }

    [Fact]
    public async Task DeleteMyAccount_RevokesCertificates_KeepsOrdersForAccounting()
    {
        await using var db = NewDb();
        var seeded = await SeedStudentAsync(db);

        await Handler(db, new Accounts(), new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        Assert.False(await db.Enrollments.IgnoreQueryFilters().AnyAsync(e => e.CertificateVerificationCode == seeded.CertificateCode));
        var order = await db.Orders.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(10m, order.Amount);
        Assert.False(order.IsDeleted);
        Assert.Equal(ErasedPerson.Email, order.BuyerEmail);

        // The id stays (Enrollment has a foreign key to the identity row, which is emptied instead).
        var enrollment = await db.Enrollments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(order.StudentUserId, enrollment.StudentUserId);
        Assert.Equal(ErasedPerson.NameAr, enrollment.StudentDisplayNameAr);
    }

    [Fact]
    public async Task DeleteMyAccount_NotesAndProjects_AreEmptiedBeforeTheSoftDelete()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);

        await Handler(db, new Accounts(), new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        var note = await db.StudentLectureNotes.IgnoreQueryFilters().SingleAsync();
        Assert.True(note.IsDeleted);
        Assert.Equal(string.Empty, note.NoteContent);
        var project = await db.ProjectSubmissions.IgnoreQueryFilters().SingleAsync();
        Assert.True(project.IsDeleted);
        Assert.Equal(string.Empty, project.GitHubRepositoryUrl);
        Assert.Empty(await db.StudentLectureNotes.ToListAsync());
    }

    [Theory]
    [InlineData(AppRoles.Instructor)]
    [InlineData(AppRoles.Admin)]
    public async Task DeleteMyAccount_IsRefusedForStaff_AndChangesNothing(string role)
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        var accounts = new Accounts();
        accounts.Roles.Add(role);

        var outcome = await Handler(db, accounts, new Sessions()).Handle(new DeleteMyAccountCommand(), default);

        Assert.Equal(DeleteMyAccountOutcome.NotAllowed, outcome.Outcome);
        Assert.Empty(accounts.Deleted);
        Assert.Equal(StudentEmail, (await db.Orders.AsNoTracking().SingleAsync()).BuyerEmail);
    }

    [Fact]
    public async Task DeleteMyAccount_WhenIdentityRefuses_ReportsFailure_AndKeepsTheSession()
    {
        await using var db = NewDb();
        await SeedStudentAsync(db);
        var sessions = new Sessions();

        var outcome = await Handler(db, new Accounts { FailDelete = true }, sessions).Handle(new DeleteMyAccountCommand(), default);

        // On SQL Server the transaction also cancels the erasure; InMemory does not support transactions, so the cancellation is not tested here.
        Assert.Equal(DeleteMyAccountOutcome.Failed, outcome.Outcome);
        Assert.Empty(sessions.Removed);
    }

    // ═══════════ On SQLite with the real interceptor and transactions ═══════════

    private static Microsoft.AspNetCore.Http.DefaultHttpContext SignedIn(string id, string email) => new()
    {
        User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
        [
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, id),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Email, email)
        ], "test"))
    };

    [Fact]
    public async Task DeleteMyAccount_OnARealDatabase_WritesNoAuditTrailOfTheErasedValues()
    {
        // Staff build the catalogue; SeedStudentAsync stamps the student's email on what she wrote. Then she deletes her account.
        var http = new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = SignedIn("admin-id", "admin@test") };
        await using var database = await Madarik.IntegrationTests.Infrastructure.SqliteTestDatabase.CreateAsync(http: http);
        await using (var db = database.NewContext())
            await SeedStudentAsync(db);
        http.HttpContext = SignedIn(StudentId, StudentEmail);

        await using (var db = database.NewContext())
        {
            // The real AnonymizeAsync (it uses the context only), so the foreign keys to AspNetUsers are exercised.
            var identity = new Madarik.Infrastructure.Identity.IdentityAccountAdminService(null!, db, TestClock.New(), new Madarik.Infrastructure.Identity.TwoFactorStatusCache(TestClock.New()));
            var outcome = await new DeleteMyAccountCommandHandler(db, User(StudentId), new RealAnonymize(identity), new Sessions(), new NoLiveSessions(),
                    new RecordingCertificatePdfs(), TestClock.New())
                .Handle(new DeleteMyAccountCommand(), default);
            Assert.Equal(DeleteMyAccountOutcome.Done, outcome.Outcome);
        }

        await using (var db = database.NewContext())
        {
            Assert.Empty(await FindTracesAsync(db, StudentEmail, StudentName, "Sara", "Haddad", "+966500000000", "10.0.0.7"));

            var row = await db.Users.AsNoTracking().SingleAsync(u => u.Id == StudentId);
            Assert.Equal(ErasedPerson.AccountEmail(StudentId), row.Email);
            Assert.Null(row.PasswordHash);
            Assert.Null(row.PhoneNumber);
            Assert.Equal(ErasedPerson.NameEn, row.FullNameEn);
            Assert.Equal(DateTimeOffset.MaxValue, row.LockoutEnd);
            Assert.Empty(await db.UserRoles.Where(r => r.UserId == StudentId).ToListAsync());
        }
    }

    [Fact]
    public async Task DeleteMyAccount_WhenIdentityRefuses_RollsBackTheErasure()
    {
        await using var database = await Madarik.IntegrationTests.Infrastructure.SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
            await SeedStudentAsync(db);

        await using (var db = database.NewContext())
        {
            var outcome = await Handler(db, new Accounts { FailDelete = true }, new Sessions()).Handle(new DeleteMyAccountCommand(), default);
            Assert.Equal(DeleteMyAccountOutcome.Failed, outcome.Outcome);
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(StudentEmail, (await db.Orders.SingleAsync()).BuyerEmail);
            Assert.Equal("my private note", (await db.StudentLectureNotes.SingleAsync()).NoteContent);
            Assert.NotNull((await db.Enrollments.SingleAsync()).CertificateVerificationCode);
        }
    }

    // ═══════════ Email change ═══════════

    private sealed class Identity : IIdentityRegistrationService
    {
        public Dictionary<string, string> Languages { get; } = new();
        public HashSet<string> TakenEmails { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Addresses held by a sign-up that was never activated (the account "squatter").</summary>
        public HashSet<string> UnconfirmedEmails { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string UserId, string Email)> Changed { get; } = [];

        public Task<IdentityOperationResult> CreateStudentAsync(string email, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindByEmailAsync(string email, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(
                TakenEmails.Contains(email) ? new("other", email, "O", "O")
                : UnconfirmedEmails.Contains(email) ? new("squatter", email, "S", "S")
                : null);
        public Task SpendPasswordHashCostAsync(string password, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> ValidatePasswordAsync(string email, string password, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default) => Task.FromResult(userId != "squatter");
        public Task<UnconfirmedSignups> GetUnconfirmedSignupsSinceAsync(DateTime sinceUtc, CancellationToken ct = default) => Task.FromResult(new UnconfirmedSignups(0, null));
        public Task<string?> CreateEmailConfirmationCodeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<EmailConfirmation> ConfirmEmailAsync(string userId, string code, string password, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ReplaceUnconfirmedSignupAsync(string userId, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc, Madarik.Domain.Entities.InstructorApplication? teachingApplication = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> CreatePasswordResetCodeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> IsResetCodeForUnactivatedAccountAsync(string email, string code, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityOperationResult> ResetPasswordAsync(string? userId, string code, string newPassword, AccountOwnerDetails? owner = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetPreferredLanguageAsync(string userId, string language, CancellationToken ct = default) { Languages[userId] = language; return Task.CompletedTask; }
        public Task<string?> CreateEmailChangeCodeAsync(string userId, string newEmail, CancellationToken ct = default) => Task.FromResult<string?>("CHANGE-CODE");
        public Task<bool> IsEmailChangeCodeValidAsync(string userId, string newEmail, string code, CancellationToken ct = default)
            => Task.FromResult(code == "CHANGE-CODE");
        public Task<IdentityOperationResult> ChangeEmailAsync(string userId, string newEmail, string code, CancellationToken ct = default)
        {
            if (code != "CHANGE-CODE") return Task.FromResult(IdentityOperationResult.Failed(["Invalid token."]));
            Changed.Add((userId, newEmail));
            return Task.FromResult(IdentityOperationResult.Success(userId));
        }
    }

    private sealed class Directory(bool? prefersArabic) : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>(userId == StudentId ? StudentEmail : null);
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((StudentName, "سارة"));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default) => Task.FromResult(prefersArabic);
    }

    private sealed class Log : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
    }

    private const string Base = "https://academy.test";

    /// <summary>The outbox JSON escapes Arabic letters as unicode escapes.</summary>
    private static string Text(OutboxMessage m) => System.Text.RegularExpressions.Regex.Unescape(m.ContentJson);

    /// <summary>The email as a reader sees it: some bodies are HTML-encoded, so Arabic arrives as character references.</summary>
    private static string Body(OutboxMessage m) =>
        System.Net.WebUtility.HtmlDecode(System.Text.Json.JsonSerializer.Deserialize<EmailRequestedDomainEvent>(m.ContentJson)!.HtmlBody);

    [Fact]
    public async Task RequestEmailChange_SendsTheLinkToTheNewAddress_AndANoticeToTheOldOne()
    {
        await using var db = NewDb();
        var handler = new RequestEmailChangeCommandHandler(User(StudentId), new Identity(), new Directory(true), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        var outcome = await handler.Handle(new RequestEmailChangeCommand("new@example.com", Base), default);

        Assert.Equal(EmailChangeRequestOutcome.Sent, outcome);
        var mails = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Equal(2, mails.Count);
        Assert.Contains(mails, m => Text(m).Contains("new@example.com") && Text(m).Contains("CHANGE-CODE"));
        Assert.Contains(mails, m => Text(m).Contains(StudentEmail) && !Text(m).Contains("CHANGE-CODE"));
        Assert.All(mails, m => Assert.Contains("مدارك", Text(m))); // the student's saved language: Arabic
    }

    [Fact]
    public async Task PasswordChanged_SendsANoticeToTheAccountEmail_InItsLanguage()
    {
        await using var db = NewDb();
        var handler = new NotifyPasswordChangedCommandHandler(User(StudentId), new Directory(false), db, new Log());

        await handler.Handle(new NotifyPasswordChangedCommand(Base), default);

        var mail = Assert.Single(await db.OutboxMessages.AsNoTracking().ToListAsync());
        Assert.Contains(StudentEmail, Text(mail));
        Assert.Contains("Your Madarik password was changed", Text(mail));
        Assert.Contains(Base + "/account/security", Text(mail));
    }

    /// <summary>
    /// Audit item 12: a bare address opens the Arabic page, so the link in an English email carries ?culture=en and the
    /// link in an Arabic one stays bare.
    /// </summary>
    [Theory]
    [InlineData(false, "/account/security?culture=en")]
    [InlineData(true, "/account/security\"")]
    public async Task AnEmailLink_OpensThePageInTheEmailsLanguage(bool arabic, string link)
    {
        await using var db = NewDb();
        var handler = new NotifyPasswordChangedCommandHandler(User(StudentId), new Directory(arabic), db, new Log());

        await handler.Handle(new NotifyPasswordChangedCommand(Base), default);

        var body = Body(Assert.Single(await db.OutboxMessages.AsNoTracking().ToListAsync()));
        Assert.Contains($"href=\"{Base}{link}", body, StringComparison.Ordinal);
        Assert.Equal(!arabic, body.Contains("culture=en", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://academy.test/courses", false, "https://academy.test/courses?culture=en")]
    [InlineData("https://academy.test/admin/courses?status=PendingReview", false, "https://academy.test/admin/courses?status=PendingReview&culture=en")]
    [InlineData("https://academy.test/courses", true, "https://academy.test/courses")]
    public void EmailLinks_CarryCultureEn_OnlyInEnglish(string url, bool arabic, string expected)
        => Assert.Equal(expected, Madarik.Application.Common.Options.AppOptions.InEmailLanguage(url, arabic));

    [Fact]
    public void IdentityErrors_AreLocalized_NotTheBuiltInEnglish()
    {
        var localizer = new Microsoft.Extensions.Localization.ResourceManagerStringLocalizerFactory(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Localization.LocalizationOptions { ResourcesPath = "Resources" }),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var describer = new Madarik.WebUI.Services.LocalizedIdentityErrorDescriber(
            new Microsoft.Extensions.Localization.StringLocalizer<Madarik.WebUI.SharedResource>(localizer));

        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar");
            Assert.Equal("كلمة المرور يجب ألا تقل عن 12 حرفاً.", describer.PasswordTooShort(12).Description);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(1, "1 hour", "ساعة واحدة")]
    [InlineData(2, "2 hours", "ساعتين")]
    [InlineData(3, "3 hours", "3 ساعات")]
    [InlineData(11, "11 hours", "11 ساعة")]
    public void LinkLifetimeText_FollowsTheArabicCountRule(int hours, string en, string ar)
    {
        var text = EmailTemplates.LinkLifetimeText(hours);
        Assert.Equal(en, text.En);
        Assert.Equal(ar, text.Ar);
    }

    /// <summary>
    /// The emails and the notice after an email-change request promise the link lifetime Identity enforces; they once
    /// said "one day" after the lifetime became 2 hours.
    /// </summary>
    [Fact]
    public async Task AccountLinkTextsPromiseTheTokenLifetime()
    {
        Assert.Equal(TimeSpan.FromHours(2), AccountLinkRules.Lifetime);

        List<(string Text, bool Arabic)> texts = [];
        foreach (var arabic in new[] { true, false })
        {
            texts.Add((Body(EmailTemplates.BuildPasswordResetEmail("a@example.com", "Sara", Base + "/reset", arabic)), arabic));
            texts.Add((Body(EmailTemplates.BuildEmailConfirmation("a@example.com", "Sara", Base + "/confirm", arabic)), arabic));

            await using var db = NewDb();
            await new RequestEmailChangeCommandHandler(User(StudentId), new Identity(), new Directory(arabic), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance)
                .Handle(new RequestEmailChangeCommand("new@example.com", Base), default);
            texts.Add((Body(await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.ContentJson.Contains("CHANGE-CODE"))), arabic));
        }

        var factory = new Microsoft.Extensions.Localization.ResourceManagerStringLocalizerFactory(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Localization.LocalizationOptions { ResourcesPath = "Resources" }),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var localizer = new Microsoft.Extensions.Localization.StringLocalizer<Madarik.WebUI.SharedResource>(factory);
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var arabic in new[] { true, false })
            {
                System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(arabic ? "ar" : "en");
                var notice = localizer["Ctl_SiteAccountSecurity_EmailChangeLinkSent"];
                Assert.False(notice.ResourceNotFound);
                texts.Add((notice.Value, arabic));
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }

        Assert.All(texts, t =>
        {
            Assert.Contains(t.Arabic ? "ساعتين" : "2 hours", t.Text);
            foreach (var stale in new[] { "one day", "24 hours", "يوم واحد", "ليوم", "24 ساعة" })
                Assert.DoesNotContain(stale, t.Text);
        });
    }

    /// <summary>
    /// An address in use answers exactly like a free one, and the same two mails leave: the alert to the current address,
    /// and one mail to the new address. For a taken address that mail is a notice to its owner, never a change link, so
    /// the requester learns nothing from the mail count or the timing.
    /// </summary>
    [Fact]
    public async Task RequestEmailChange_ToAnAddressInUse_LooksTheSame_AndSendsNoChangeLink()
    {
        await using var db = NewDb();
        var identity = new Identity();
        identity.TakenEmails.Add("taken@example.com");
        var handler = new RequestEmailChangeCommandHandler(User(StudentId), identity, new Directory(false), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        Assert.Equal(EmailChangeRequestOutcome.Sent, await handler.Handle(new RequestEmailChangeCommand("taken@example.com", Base), default));

        var mails = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Equal(["sara@example.com", "taken@example.com"], mails.Select(m => m.Recipient).Order());
        Assert.DoesNotContain(mails, m => m.ContentJson.Contains("CHANGE-CODE"));
    }

    /// <summary>F13: each request mails an address the requester chose, so one account gets a few an hour.</summary>
    [Fact]
    public async Task RequestEmailChange_TheFourthInAnHour_IsRefused_AndMailsNobody()
    {
        await using var db = NewDb();
        var handler = new RequestEmailChangeCommandHandler(User(StudentId), new Identity(), new Directory(false), db, new Log(), RealThrottle(), TestEmailKeys.Instance);

        for (var i = 0; i < RequestEmailChangeCommandHandler.MaxPerHour; i++)
            Assert.Equal(EmailChangeRequestOutcome.Sent, await handler.Handle(new RequestEmailChangeCommand($"new{i}@example.com", Base), default));
        var before = await db.OutboxMessages.CountAsync();

        Assert.Equal(EmailChangeRequestOutcome.TooManyRequests, await handler.Handle(new RequestEmailChangeCommand("new9@example.com", Base), default));
        Assert.Equal(before, await db.OutboxMessages.CountAsync());
    }

    /// <summary>F8: "+tag" and Gmail dot variants land in one inbox, so they share its one message per two minutes.</summary>
    [Fact]
    public async Task RequestEmailChange_ToOtherSpellingsOfOneInbox_MailsItOnce()
    {
        await using var db = NewDb();
        var throttle = RealThrottle();
        foreach (var (user, address) in new[] { ("a", "victim+1@gmail.com"), ("b", "v.ictim@gmail.com"), ("c", "victim+2@googlemail.com") })
        {
            await new RequestEmailChangeCommandHandler(User(user, $"{user}@example.com"), new Identity(), new DirectoryOf(user), db, new Log(), throttle, TestEmailKeys.Instance)
                .Handle(new RequestEmailChangeCommand(address, Base), default);
        }

        var links = await db.OutboxMessages.AsNoTracking().Where(m => m.ContentJson.Contains("CHANGE-CODE")).ToListAsync();
        Assert.Single(links);
    }

    /// <summary>F10: a sign-up that was never activated does not hold its address against an email change.</summary>
    [Fact]
    public async Task RequestEmailChange_ToAnAddressOfAnUnconfirmedSignup_SendsTheLink()
    {
        await using var db = NewDb();
        var identity = new Identity();
        identity.UnconfirmedEmails.Add("mine@example.com");
        var handler = new RequestEmailChangeCommandHandler(User(StudentId), identity, new Directory(false), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        await handler.Handle(new RequestEmailChangeCommand("mine@example.com", Base), default);

        var toNew = await db.OutboxMessages.AsNoTracking().Where(m => m.Recipient == "mine@example.com").ToListAsync();
        Assert.Contains(toNew, m => m.ContentJson.Contains("CHANGE-CODE"));
    }

    [Fact]
    public async Task ConfirmEmailChange_ToAnAddressOfAnUnconfirmedSignup_ErasesItAndChanges()
    {
        await using var db = NewDb();
        var identity = new Identity();
        identity.UnconfirmedEmails.Add("mine@example.com");
        var accounts = new Accounts();
        var handler = new ConfirmEmailChangeCommandHandler(identity, new Directory(false), db, new Log(), accounts);

        Assert.False(await handler.Handle(new ConfirmEmailChangeCommand(StudentId, "mine@example.com", "WRONG", Base), default));
        Assert.Empty(accounts.Deleted);   // a dead link frees nothing

        Assert.True(await handler.Handle(new ConfirmEmailChangeCommand(StudentId, "mine@example.com", "CHANGE-CODE", Base), default));
        Assert.Equal(["squatter"], accounts.Deleted);
        Assert.Equal([(StudentId, "mine@example.com")], identity.Changed);
    }

    private static IRequestThrottle RealThrottle()
        => new Madarik.Infrastructure.Caching.DistributedRequestThrottle(
            new Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache(
                Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Caching.Memory.MemoryDistributedCacheOptions())),
            TestClock.New(), NullLogger<Madarik.Infrastructure.Caching.DistributedRequestThrottle>.Instance);

    private sealed class DirectoryOf(string userId) : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string id, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@example.com");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string id, CancellationToken ct = default) => Task.FromResult<(string?, string?)>(("U", "U"));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default) => Task.FromResult<bool?>(false);
    }

    [Fact]
    public async Task RequestEmailChange_ToTheSameAddress_IsReported()
    {
        await using var db = NewDb();
        var handler = new RequestEmailChangeCommandHandler(User(StudentId), new Identity(), new Directory(false), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        Assert.Equal(EmailChangeRequestOutcome.SameAsCurrent,
            await handler.Handle(new RequestEmailChangeCommand(StudentEmail.ToUpperInvariant(), Base), default));
    }

    [Fact]
    public async Task ConfirmEmailChange_MovesOrdersToTheNewAddress_AndWarnsTheOldOne()
    {
        await using var db = NewDb();
        db.Add(new Order(StudentId, Guid.NewGuid(), 10m, StudentEmail));
        await db.SaveChangesAsync();
        var identity = new Identity();
        var handler = new ConfirmEmailChangeCommandHandler(identity, new Directory(false), db, new Log(), new Accounts());

        Assert.False(await handler.Handle(new ConfirmEmailChangeCommand(StudentId, "new@example.com", "WRONG", Base), default));
        Assert.True(await handler.Handle(new ConfirmEmailChangeCommand(StudentId, "new@example.com", "CHANGE-CODE", Base), default));

        Assert.Equal([(StudentId, "new@example.com")], identity.Changed);
        Assert.Equal("new@example.com", (await db.Orders.AsNoTracking().SingleAsync()).BuyerEmail);
        Assert.Contains(await db.OutboxMessages.AsNoTracking().ToListAsync(), m => Text(m).Contains(StudentEmail));
    }

    [Fact]
    public async Task EverySecurityTemplate_IsHighPriority()
    {
        await using var db = NewDb();
        var identity = new Identity();
        identity.TakenEmails.Add("taken@example.com");

        await new RequestEmailChangeCommandHandler(User(StudentId), new Identity(), new Directory(false), db, new Log(), UnlimitedThrottle.Instance, TestEmailKeys.Instance)
            .Handle(new RequestEmailChangeCommand("new@example.com", Base), default);
        await new ConfirmEmailChangeCommandHandler(new Identity(), new Directory(false), db, new Log(), new Accounts())
            .Handle(new ConfirmEmailChangeCommand(StudentId, "new@example.com", "CHANGE-CODE", Base), default);
        await new NotifyPasswordChangedCommandHandler(User(StudentId), new Directory(false), db, new Log())
            .Handle(new NotifyPasswordChangedCommand(Base), default);
        await new RegisterAccountCommandHandler(identity, db, new Log(), new Directory(false), UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance)
            .Handle(new RegisterAccountCommand("taken@example.com", "Passw0rd!", "Someone", null, null, Base, true), default);

        // email-change link, notice to the old address, email-changed notice, password-changed notice, sign-up notice
        var queued = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Equal(5, queued.Count);
        Assert.All(queued, m => Assert.Equal(OutboxPriority.High, m.Priority));
        Assert.Equal(OutboxPriority.High, EmailTemplates.BuildEmailConfirmation(StudentEmail, StudentName, Base, false).Priority);
        Assert.Equal(OutboxPriority.High, EmailTemplates.BuildPasswordResetEmail(StudentEmail, StudentName, Base, false).Priority);

        // Everything else stays Normal.
        Assert.Equal(OutboxPriority.Normal, EmailTemplates.BuildGenericNotificationEmail(StudentEmail, "s", "e", "h", "b", "c", Base, false).Priority);
        Assert.Equal(OutboxPriority.Normal, EmailTemplates.BuildCourseCompletedCertificateEmail(StudentEmail, StudentName, "Course", Base, false).Priority);
    }

    /// <summary>
    /// High priority is set only by the templates: a new security notice must use BuildAccountSecurityEmail (which also
    /// gives it the "account security" heading) instead of passing a priority to the generic template.
    /// </summary>
    [Fact]
    public void SecurityMail_IsHighPriorityOnlyThroughTheTemplates()
    {
        string[] skipped = ["bin", "obj", "Migrations"];
        var offenders = System.IO.Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(RepoPaths.Root, f).Split(Path.DirectorySeparatorChar).Any(skipped.Contains))
            .Where(f => Path.GetFileName(f) != "EmailTemplates.cs")
            .Where(f => File.ReadAllText(f) is var text && (text.Contains("OutboxPriority.High", StringComparison.Ordinal) ||
                                                            text.Contains("\"ACCOUNT SECURITY\"", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.Empty(offenders);
        var notice = EmailTemplates.BuildAccountSecurityEmail(StudentEmail, "s", "h", "b", "c", Base, isArabic: false);
        Assert.Equal(OutboxPriority.High, notice.Priority);
        Assert.Contains("Account security", notice.ContentJson);
    }

    // ═══════════ Email language ═══════════

    [Fact]
    public async Task PreferredLanguage_IsSavedForTheSignedInUser_AndRejectsOtherValues()
    {
        var identity = new Identity();
        var handler = new SetMyPreferredLanguageCommandHandler(User(StudentId), identity);

        Assert.True(await handler.Handle(new SetMyPreferredLanguageCommand("ar"), default));
        Assert.Equal("ar", identity.Languages[StudentId]);

        var validator = new SetMyPreferredLanguageCommandValidator();
        Assert.False(validator.Validate(new SetMyPreferredLanguageCommand("fr")).IsValid);
    }

    [Fact]
    public async Task EmailLanguage_UsesTheRecipientsSavedLanguage_NotTheCurrentRequest()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en");
            Assert.True(await EmailLanguage.PrefersArabicAsync(new Directory(true), StudentEmail, default));
            Assert.False(await EmailLanguage.PrefersArabicAsync(new Directory(null), StudentEmail, default));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }
}
