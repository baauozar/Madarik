using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Instructors.Announcements;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>An instructor can edit a quiz question, a quiz's title and pass mark, and an announcement, not only create and delete them.</summary>
public sealed class InstructorEditsQuizAndAnnouncementTests
{
    private const string Owner = "owner-user";
    private const string Stranger = "stranger-user";

    private sealed record Seed(Guid Course, Guid Section, Guid Quiz, Guid Question, Guid Announcement);

    private static async Task<(AppDbContext Db, Seed Ids)> ArrangeAsync(CourseStatus status = CourseStatus.Published)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"QuizEdit_{Guid.NewGuid():N}").Options);
        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", null, Owner);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var course = new Course("Owned course", "دورة مملوكة", "owned-course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 120, status);
        var section = new CourseSection(course.Id, "Section", "قسم", 1);
        var quiz = new CourseQuiz(section.Id, "Quiz", "اختبار", 70);
        var question = new QuizQuestion(quiz.Id, "Q1", "س1", "a", "b", "c", "d", 0);
        var announcement = new CourseAnnouncement(course.Id, "Welcome", "First week plan.", false);
        db.AddRange(owner, category, course, section, quiz, question, announcement);
        await db.SaveChangesAsync();
        return (db, new Seed(course.Id, section.Id, quiz.Id, question.Id, announcement.Id));
    }

    private static UpdateQuizQuestionCommand EditQuestion(Seed ids, byte[]? version = null, int correct = 2)
        => new(ids.Course, ids.Question, "Changed?", "تغيّر؟", "w", "x", "y", "z", correct, version);

    // --- question ---

    [Fact]
    public async Task TheOwner_EditsAQuestion_TextOptionsAndAnswerChange()
    {
        var (db, ids) = await ArrangeAsync(CourseStatus.Draft);
        await new UpdateQuizQuestionCommandHandler(db, TestUser.Instructor(Owner)).Handle(EditQuestion(ids), default);

        var saved = await db.QuizQuestions.AsNoTracking().SingleAsync();
        Assert.Equal(("Changed?", "w", "z", 2), (saved.QuestionTextEn, saved.OptionA, saved.OptionD, saved.CorrectOptionIndex));
    }

    [Fact]
    public async Task EditingAQuestion_DoesNotRegradeAnAttemptAlreadyMade()
    {
        var (db, ids) = await ArrangeAsync(CourseStatus.Draft);
        db.Add(new QuizAttempt(ids.Quiz, "student", 100, true, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        await db.SaveChangesAsync();

        await new UpdateQuizQuestionCommandHandler(db, TestUser.Instructor(Owner)).Handle(EditQuestion(ids), default);

        var attempt = await db.QuizAttempts.AsNoTracking().SingleAsync();
        Assert.Equal((100, true), (attempt.ScorePercentage, attempt.IsPassed));
    }

    [Fact]
    public async Task AQuestionEditedByAnotherInstructor_IsNotFound_AndKeepsItsText()
    {
        var (db, ids) = await ArrangeAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateQuizQuestionCommandHandler(db, TestUser.Instructor(Stranger)).Handle(EditQuestion(ids), default).AsTask());
        Assert.Equal("Q1", (await db.QuizQuestions.AsNoTracking().SingleAsync()).QuestionTextEn);
    }

    [Fact]
    public async Task AQuestionPostedWithAnotherCoursesId_IsNotFound()
    {
        var (db, ids) = await ArrangeAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateQuizQuestionCommandHandler(db, TestUser.Admin()).Handle(EditQuestion(ids) with { CourseId = Guid.NewGuid() }, default).AsTask());
    }

    [Fact]
    public async Task EditingAQuestionInAPublishedCourse_SendsItBackToReview_UnlessAnAdminDoesIt()
    {
        var (db, ids) = await ArrangeAsync();
        await new UpdateQuizQuestionCommandHandler(db, TestUser.Admin()).Handle(EditQuestion(ids), default);
        Assert.Equal(CourseStatus.Published, (await db.Courses.AsNoTracking().SingleAsync()).Status);

        await new UpdateQuizQuestionCommandHandler(db, TestUser.Instructor(Owner)).Handle(EditQuestion(ids, correct: 1), default);
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task AStaleQuestionForm_IsRefused_AndNothingIsOverwritten()
    {
        var (db, ids) = await ArrangeAsync(CourseStatus.Draft);
        var question = await db.QuizQuestions.SingleAsync();
        question.RowVersion = [2, 2, 2, 2, 2, 2, 2, 2];
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new UpdateQuizQuestionCommandHandler(db, TestUser.Instructor(Owner)).Handle(EditQuestion(ids, [1, 1, 1, 1, 1, 1, 1, 1]), default).AsTask());
        Assert.Equal("Q1", (await db.QuizQuestions.AsNoTracking().SingleAsync()).QuestionTextEn);
    }

    [Theory]
    [InlineData("", "a", 0, false)]          // the question needs its English text
    [InlineData("Q", "", 0, false)]          // every option is filled
    [InlineData("Q", "a", -1, false)]        // no answer chosen
    [InlineData("Q", "a", 4, false)]         // not one of A to D
    [InlineData("Q", "a", 3, true)]
    public void QuestionValidator_RefusesAnIncompleteQuestion(string text, string option, int correct, bool valid)
    {
        var command = new UpdateQuizQuestionCommand(Guid.NewGuid(), Guid.NewGuid(), text, "", option, "b", "c", "d", correct, null);
        Assert.Equal(valid, new UpdateQuizQuestionCommandValidator().Validate(command).IsValid);
    }

    // --- settings ---

    [Fact]
    public async Task TheOwner_ChangesThePassMarkAndTitle()
    {
        var (db, ids) = await ArrangeAsync(CourseStatus.Draft);
        await new UpdateQuizSettingsCommandHandler(db, TestUser.Instructor(Owner)).Handle(
            new UpdateQuizSettingsCommand(ids.Course, ids.Section, "Final check", "المراجعة", 85, null, null), default);

        var quiz = await db.CourseQuizzes.AsNoTracking().SingleAsync();
        Assert.Equal(("Final check", "المراجعة", 85), (quiz.TitleEn, quiz.TitleAr, quiz.PassingScorePercentage));
    }

    [Fact]
    public async Task QuizSettingsOfAnotherInstructor_AreNotFound_AndStayAsTheyWere()
    {
        var (db, ids) = await ArrangeAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateQuizSettingsCommandHandler(db, TestUser.Instructor(Stranger)).Handle(
                new UpdateQuizSettingsCommand(ids.Course, ids.Section, "X", "س", 10, null, null), default).AsTask());
        Assert.Equal(70, (await db.CourseQuizzes.AsNoTracking().SingleAsync()).PassingScorePercentage);
    }

    [Fact]
    public async Task ChangingThePassMark_OfAPublishedCourse_SendsItBackToReview()
    {
        var (db, ids) = await ArrangeAsync();
        await new UpdateQuizSettingsCommandHandler(db, TestUser.Instructor(Owner)).Handle(
            new UpdateQuizSettingsCommand(ids.Course, ids.Section, "Quiz", "اختبار", 50, null, null), default);
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.AsNoTracking().SingleAsync()).Status);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void PassMarkValidator_AcceptsOneToOneHundred(int mark, bool valid)
        => Assert.Equal(valid, new UpdateQuizSettingsCommandValidator()
            .Validate(new UpdateQuizSettingsCommand(Guid.NewGuid(), Guid.NewGuid(), "Quiz", "اختبار", mark, null, null)).IsValid);

    [Fact]
    public async Task TheOwner_SetsAndClearsTheQuizCooldown()
    {
        var (db, ids) = await ArrangeAsync(CourseStatus.Draft);
        Assert.Null((await db.CourseQuizzes.AsNoTracking().SingleAsync()).CooldownSeconds);

        var handler = new UpdateQuizSettingsCommandHandler(db, TestUser.Instructor(Owner));
        await handler.Handle(new UpdateQuizSettingsCommand(ids.Course, ids.Section, "Quiz", "اختبار", 70, 600, null), default);
        Assert.Equal(600, (await db.CourseQuizzes.AsNoTracking().SingleAsync()).CooldownSeconds);

        await handler.Handle(new UpdateQuizSettingsCommand(ids.Course, ids.Section, "Quiz", "اختبار", 70, null, null), default);
        Assert.Null((await db.CourseQuizzes.AsNoTracking().SingleAsync()).CooldownSeconds);
    }

    [Fact]
    public async Task AnotherInstructor_CannotChangeTheQuizCooldown()
    {
        var (db, ids) = await ArrangeAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateQuizSettingsCommandHandler(db, TestUser.Instructor(Stranger)).Handle(
                new UpdateQuizSettingsCommand(ids.Course, ids.Section, "Quiz", "اختبار", 70, 900, null), default).AsTask());
        Assert.Null((await db.CourseQuizzes.AsNoTracking().SingleAsync()).CooldownSeconds);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(86400, true)]
    [InlineData(86401, false)]
    public void CooldownValidator_AcceptsNothingOrZeroToOneDay(int? seconds, bool valid)
        => Assert.Equal(valid, new UpdateQuizSettingsCommandValidator()
            .Validate(new UpdateQuizSettingsCommand(Guid.NewGuid(), Guid.NewGuid(), "Quiz", "اختبار", 70, seconds, null)).IsValid);

    [Theory]
    [InlineData(-1)]
    [InlineData(86401)]
    public void TheQuiz_RefusesACooldownOutsideZeroToOneDay(int seconds)
        => Assert.Throws<Madarik.Domain.Exceptions.BusinessRuleException>(() =>
            new CourseQuiz(Guid.NewGuid(), "Quiz", "اختبار", 70).UpdateSettings("Quiz", "اختبار", 70, seconds));

    // --- announcement ---

    private static UpdateCourseAnnouncementCommand EditAnnouncement(Seed ids, byte[]? version = null)
        => new(ids.Announcement, "Moved to Friday", "We meet at 18:00.", true, version);

    [Fact]
    public async Task TheOwner_EditsAnAnnouncement_TextAndPin()
    {
        var (db, ids) = await ArrangeAsync();
        var owner = TestUser.Instructor(Owner);
        await new UpdateCourseAnnouncementCommandHandler(db, owner, new ClassroomAccessService(db, owner)).Handle(EditAnnouncement(ids), default);

        var saved = await db.CourseAnnouncements.AsNoTracking().SingleAsync();
        Assert.Equal(("Moved to Friday", "We meet at 18:00.", true), (saved.Title, saved.Content, saved.IsPinned));
        Assert.Empty(db.OutboxMessages);   // nobody is emailed again
    }

    [Fact]
    public async Task AnotherInstructor_CannotEditOrOpenAnAnnouncement()
    {
        var (db, ids) = await ArrangeAsync();
        var stranger = TestUser.Instructor(Stranger);
        var access = new ClassroomAccessService(db, stranger);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateCourseAnnouncementCommandHandler(db, stranger, access).Handle(EditAnnouncement(ids), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetCourseAnnouncementForEditQueryHandler(db, stranger, access).Handle(new GetCourseAnnouncementForEditQuery(ids.Announcement), default).AsTask());
        Assert.Equal("Welcome", (await db.CourseAnnouncements.AsNoTracking().SingleAsync()).Title);
    }

    [Fact]
    public async Task AnAdmin_CanEditAnAnnouncement()
    {
        var (db, ids) = await ArrangeAsync();
        var admin = TestUser.Admin();
        await new UpdateCourseAnnouncementCommandHandler(db, admin, new ClassroomAccessService(db, admin)).Handle(EditAnnouncement(ids), default);
        Assert.Equal("Moved to Friday", (await db.CourseAnnouncements.AsNoTracking().SingleAsync()).Title);
    }

    [Fact]
    public async Task AStaleAnnouncementForm_IsRefused()
    {
        var (db, ids) = await ArrangeAsync();
        var announcement = await db.CourseAnnouncements.SingleAsync();
        announcement.RowVersion = [2, 2, 2, 2, 2, 2, 2, 2];
        await db.SaveChangesAsync();
        var owner = TestUser.Instructor(Owner);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new UpdateCourseAnnouncementCommandHandler(db, owner, new ClassroomAccessService(db, owner))
                .Handle(EditAnnouncement(ids, [1, 1, 1, 1, 1, 1, 1, 1]), default).AsTask());
        Assert.Equal("Welcome", (await db.CourseAnnouncements.AsNoTracking().SingleAsync()).Title);
    }

    [Theory]
    [InlineData("", "text", false)]
    [InlineData("Title", "", false)]
    [InlineData("Title", "text", true)]
    public void AnnouncementValidator_NeedsATitleAndText(string title, string content, bool valid)
        => Assert.Equal(valid, new UpdateCourseAnnouncementCommandValidator()
            .Validate(new UpdateCourseAnnouncementCommand(Guid.NewGuid(), title, content, false, null)).IsValid);
}
