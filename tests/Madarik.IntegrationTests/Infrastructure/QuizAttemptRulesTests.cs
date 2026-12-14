using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>Short quiz rules: grading on the server, the attempt limit, and the waiting period.</summary>
public sealed class QuizAttemptRulesTests
{
    private static TestUser Student(string id) => new(id, AppRoles.Student) { DisplayName = id };

    private sealed class NoDirectory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
    }

    private static async Task<(Guid QuizId, Guid QuestionId)> SeedAsync(AppDbContext db)
    {
        foreach (var id in new[] { "instructor-id", "student" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var quiz = new CourseQuiz(section.Id, "Quiz", "اختبار", passingScorePercentage: 70);
        var question = new QuizQuestion(quiz.Id, "2+2?", "2+2؟", "3", "4", "5", "6", correctOptionIndex: 1);
        db.AddRange(course, section, quiz, question, new Enrollment("student", course.Id));
        await db.SaveChangesAsync();
        return (quiz.Id, question.Id);
    }

    private static SubmitQuizAttemptCommandHandler Handler(AppDbContext db, int maxAttempts, int cooldownSeconds, TimeProvider? clock = null) => new(
        db, new ClassroomAccessService(db, Student("student")),
        Options.Create(new ClassroomOptions { MaxQuizAttempts = maxAttempts, QuizCooldownSeconds = cooldownSeconds }),
        TestCompletion.For(db), clock ?? TestClock.New(), UnlimitedThrottle.Instance);

    [Fact]
    public async Task Score_IsComputedOnTheServer()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);

        await using var ctx = database.NewContext();
        var wrong = await Handler(ctx, 5, 0).Handle(new SubmitQuizAttemptCommand(quizId, "student", new Dictionary<Guid, int> { [questionId] = 0 }), default);
        var right = await Handler(ctx, 5, 0).Handle(new SubmitQuizAttemptCommand(quizId, "student", new Dictionary<Guid, int> { [questionId] = 1 }), default);

        Assert.Equal((0, false), (wrong.ScorePercentage, wrong.Passed));
        Assert.Equal((100, true), (right.ScorePercentage, right.Passed));
    }

    [Fact]
    public async Task AttemptLimit_IsEnforced()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };

        await using var ctx = database.NewContext();
        await Handler(ctx, 2, 0).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
        await Handler(ctx, 2, 0).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 2, 0).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());
    }

    [Fact]
    public async Task UsedUpAttempts_ComeBackAfterTheWindow()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };
        var clock = new FakeTimeProvider(new DateTimeOffset(2031, 1, 1, 9, 0, 0, TimeSpan.Zero));

        await using var ctx = database.NewContext();
        await Handler(ctx, 1, 0, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);

        clock.Advance(TimeSpan.FromHours(23));
        var refused = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 1, 0, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());
        Assert.Contains("try again in 1 hour.", refused.Message);

        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        var retry = await Handler(ctx, 1, 0, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", new Dictionary<Guid, int> { [questionId] = 1 }), default);
        Assert.True(retry.Passed);
    }

    [Fact]
    public async Task Cooldown_RefusesAnImmediateRetry()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };

        await using var ctx = database.NewContext();
        await Handler(ctx, 5, 300).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 5, 300).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());
    }

    private static async Task SetQuizCooldownAsync(AppDbContext db, Guid quizId, int? seconds)
    {
        var quiz = await db.CourseQuizzes.SingleAsync(q => q.Id == quizId);
        quiz.UpdateSettings(quiz.TitleEn, quiz.TitleAr, quiz.PassingScorePercentage, seconds);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task QuizWithoutItsOwnCooldown_UsesTheSiteWideOne()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };
        var clock = new FakeTimeProvider(new DateTimeOffset(2031, 1, 1, 9, 0, 0, TimeSpan.Zero));

        await using var ctx = database.NewContext();
        await Handler(ctx, 5, 300, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
        clock.Advance(TimeSpan.FromSeconds(100));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 5, 300, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());
    }

    [Fact]
    public async Task QuizCooldown_OverridesTheSiteWideOne_InBothDirections()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };
        var clock = new FakeTimeProvider(new DateTimeOffset(2031, 1, 1, 9, 0, 0, TimeSpan.Zero));

        await using var ctx = database.NewContext();

        // A longer wait on the quiz than on the site: 60 s site-wide, 600 s on the quiz.
        await SetQuizCooldownAsync(ctx, quizId, 600);
        await Handler(ctx, 9, 60, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
        clock.Advance(TimeSpan.FromSeconds(120));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 9, 60, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());
        clock.Advance(TimeSpan.FromSeconds(481));
        await Handler(ctx, 9, 60, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);

        // 0 on the quiz switches the site-wide wait off for it.
        await SetQuizCooldownAsync(ctx, quizId, 0);
        await Handler(ctx, 9, 3600, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
    }

    [Fact]
    public async Task Cooldown_IsMeasuredWithTheInjectedClock()
    {
        // The attempt used to be stamped with DateTime.UtcNow while the handler compared against TimeProvider.
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid quizId, questionId;
        await using (var db = database.NewContext()) (quizId, questionId) = await SeedAsync(db);
        var answers = new Dictionary<Guid, int> { [questionId] = 0 };
        var clock = new FakeTimeProvider(new DateTimeOffset(2031, 1, 1, 9, 0, 0, TimeSpan.Zero));

        await using var ctx = database.NewContext();
        await Handler(ctx, 5, 300, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, (await ctx.QuizAttempts.AsNoTracking().SingleAsync()).AttemptedAtUtc);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Handler(ctx, 5, 300, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default).AsTask());

        clock.Advance(TimeSpan.FromSeconds(301));
        await Handler(ctx, 5, 300, clock).Handle(new SubmitQuizAttemptCommand(quizId, "student", answers), default);
    }
}
