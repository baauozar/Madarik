using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses;
using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Application.Features.Courses.Commands.DeleteMyReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// a student withdraws their own review, lesson question or reply. Only the author with a live enrolment may
/// do it; another student, the course's instructor, an admin, a refunded author and a second delete are all told not found,
/// and nothing changes. A review delete recounts the ratings; a question takes its replies with it; the audit row carries the
/// item id, never its text.
/// </summary>
public sealed class StudentsDeleteTheirOwnItemsTests
{
    private const string Author = "author-student";
    private const string Classmate = "classmate-student";
    private const string Teacher = "course-teacher";
    private const string AuthorsComment = "A clear course with useful examples";
    private const string AuthorsQuestion = "Why does the loop stop early here?";

    private sealed record Seeded(AppDbContext Db, Guid CourseId, Guid InstructorId, Guid LectureId, Guid AuthorEnrollmentId);

    private static async Task<Seeded> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Madarik_OwnDeletes_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", Teacher);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            200m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "Section", "قسم", 1);
        var lecture = new CourseLecture(section.Id, "Lesson", "درس", "05:00", 1);
        var authorEnrollment = new Enrollment(Author, course.Id, "Author", "كاتب");
        db.AddRange(category, instructor, course, section, lecture, authorEnrollment, new Enrollment(Classmate, course.Id, "Mate", "زميل"));
        await db.SaveChangesAsync();
        return new Seeded(db, course.Id, instructor.Id, lecture.Id, authorEnrollment.Id);
    }

    private static async Task<Guid> ReviewAsync(Seeded s, string userId, int rating, string comment) =>
        await new CreateCourseReviewCommandHandler(s.Db, TestUser.Student(userId))
            .Handle(new CreateCourseReviewCommand(s.CourseId, userId, userId, rating, comment), default);

    private static Task<bool> DeleteReview(Seeded s, TestUser user, Guid reviewId, RecordingAudit? audit = null) =>
        new DeleteMyCourseReviewCommandHandler(s.Db, user, audit ?? new RecordingAudit())
            .Handle(new DeleteMyCourseReviewCommand(reviewId), default).AsTask();

    private static Task<bool> DeleteQuestion(Seeded s, TestUser user, Guid questionId, RecordingAudit? audit = null) =>
        new DeleteMyLectureQuestionCommandHandler(s.Db, user, audit ?? new RecordingAudit())
            .Handle(new DeleteMyLectureQuestionCommand(questionId), default).AsTask();

    private static Task<bool> DeleteReply(Seeded s, TestUser user, Guid answerId, RecordingAudit? audit = null) =>
        new DeleteMyLectureAnswerCommandHandler(s.Db, user, audit ?? new RecordingAudit())
            .Handle(new DeleteMyLectureAnswerCommand(answerId), default).AsTask();

    private static async Task<(Guid Question, Guid TeacherReply, Guid ClassmateReply)> QuestionWithRepliesAsync(Seeded s)
    {
        var question = new LectureQuestion(s.LectureId, Author, "Author", 30, AuthorsQuestion);
        var teacherReply = new LectureAnswer(question.Id, Teacher, "Teacher", true, "It stops at the break statement.");
        var classmateReply = new LectureAnswer(question.Id, Classmate, "Mate", false, "Same question here.");
        s.Db.AddRange(question, teacherReply, classmateReply);
        await s.Db.SaveChangesAsync();
        s.Db.ChangeTracker.Clear();
        return (question.Id, teacherReply.Id, classmateReply.Id);
    }

    private static async Task RefundAuthorAsync(Seeded s)
    {
        (await s.Db.Enrollments.SingleAsync(e => e.Id == s.AuthorEnrollmentId)).MarkDeleted();
        await s.Db.SaveChangesAsync();
        s.Db.ChangeTracker.Clear();
    }

    public static TheoryData<string> NotTheAuthor => ["classmate", "instructor", "admin"];

    private static TestUser Someone(string who) => who switch
    {
        "classmate" => TestUser.Student(Classmate),
        "instructor" => TestUser.Instructor(Teacher),
        _ => TestUser.Admin(),
    };

    // ---- Reviews ----

    [Fact]
    public async Task DeleteOwnReview_WithdrawsIt_AndRecountsTheCourseAndInstructorRatings()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 1, AuthorsComment);
        await ReviewAsync(s, Classmate, 5, "Great course overall");
        Assert.Equal(2, (await s.Db.Courses.SingleAsync()).ReviewsCount);
        var audit = new RecordingAudit();

        Assert.True(await DeleteReview(s, TestUser.Student(Author), mine, audit));

        Assert.Equal(1, (await s.Db.Courses.AsNoTracking().SingleAsync()).ReviewsCount);
        Assert.Equal(5m, (await s.Db.InstructorProfiles.AsNoTracking().SingleAsync(i => i.Id == s.InstructorId)).AverageRating);
        Assert.True((await s.Db.CourseReviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == mine)).IsDeleted);
        var row = Assert.Single(audit.Rows);
        Assert.Equal(DeleteMyCourseReviewCommandHandler.Action, row.Action);
        Assert.Equal($"Id={mine}", row.Details);
        Assert.DoesNotContain(AuthorsComment, row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteTheLastReview_LeavesNoReviewsAndAZeroRating()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 4, AuthorsComment);

        await DeleteReview(s, TestUser.Student(Author), mine);

        Assert.Equal(0, (await s.Db.Courses.AsNoTracking().SingleAsync()).ReviewsCount);
        Assert.Equal(0m, (await s.Db.InstructorProfiles.AsNoTracking().SingleAsync()).AverageRating);
    }

    [Fact]
    public async Task AfterDeletingTheReview_TheFormIsEmpty_AndANewReviewIsAFreshRow()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 2, AuthorsComment);
        await DeleteReview(s, TestUser.Student(Author), mine);

        var viewer = await new GetCourseViewerStateQueryHandler(s.Db, TestUser.Student(Author)).Handle(new GetCourseViewerStateQuery(s.CourseId), default);
        Assert.False(viewer.HasReviewed);
        Assert.Null(viewer.MyReviewId);

        var fresh = await ReviewAsync(s, Author, 5, "Second look, much better now");
        Assert.NotEqual(mine, fresh);
        Assert.True((await s.Db.CourseReviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == mine)).IsDeleted);
        Assert.Equal(1, (await s.Db.Courses.AsNoTracking().SingleAsync()).ReviewsCount);
    }

    [Fact]
    public async Task TheViewerState_NamesTheViewersOwnReview()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 3, AuthorsComment);
        await ReviewAsync(s, Classmate, 5, "Great course overall");

        var viewer = await new GetCourseViewerStateQueryHandler(s.Db, TestUser.Student(Author)).Handle(new GetCourseViewerStateQuery(s.CourseId), default);

        Assert.Equal(mine, viewer.MyReviewId);
    }

    [Theory]
    [MemberData(nameof(NotTheAuthor))]
    public async Task SomeoneElsesReview_IsNotFound_AndNothingChanges(string who)
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 4, AuthorsComment);
        s.Db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReview(s, Someone(who), mine));

        Assert.False((await s.Db.CourseReviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == mine)).IsDeleted);
        Assert.Equal(1, (await s.Db.Courses.AsNoTracking().SingleAsync()).ReviewsCount);
    }

    [Fact]
    public async Task ARefundedAuthor_IsToldNotFound_AndTheReviewStays()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 4, AuthorsComment);
        await RefundAuthorAsync(s);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReview(s, TestUser.Student(Author), mine));

        Assert.False((await s.Db.CourseReviews.AsNoTracking().SingleAsync(r => r.Id == mine)).IsDeleted);
    }

    [Fact]
    public async Task DeletingTheReviewTwice_IsNotFoundTheSecondTime()
    {
        var s = await SeedAsync();
        var mine = await ReviewAsync(s, Author, 4, AuthorsComment);
        var audit = new RecordingAudit();

        await DeleteReview(s, TestUser.Student(Author), mine, audit);
        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReview(s, TestUser.Student(Author), mine, audit));

        Assert.Single(audit.Rows);
    }

    // ---- Lesson questions and replies ----

    [Fact]
    public async Task DeleteOwnQuestion_RemovesItsRepliesWithIt()
    {
        var s = await SeedAsync();
        var (question, teacherReply, classmateReply) = await QuestionWithRepliesAsync(s);
        var audit = new RecordingAudit();

        Assert.True(await DeleteQuestion(s, TestUser.Student(Author), question, audit));

        Assert.False(await s.Db.LectureQuestions.AnyAsync(q => q.Id == question));
        Assert.False(await s.Db.LectureAnswers.AnyAsync());
        var deleted = await s.Db.LectureAnswers.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.Id == teacherReply || a.Id == classmateReply).Select(a => a.IsDeleted).ToListAsync();
        Assert.Equal(2, deleted.Count);
        Assert.All(deleted, Assert.True);
        var row = Assert.Single(audit.Rows);
        Assert.Equal(DeleteMyLectureQuestionCommandHandler.Action, row.Action);
        Assert.Equal($"Id={question}", row.Details);
        Assert.DoesNotContain(AuthorsQuestion, row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AQuestionTheInstructorAnswered_IsStillDeletableByItsAuthor()
    {
        var s = await SeedAsync();
        var (question, _, _) = await QuestionWithRepliesAsync(s);
        (await s.Db.LectureQuestions.SingleAsync()).MarkResolved();
        await s.Db.SaveChangesAsync();

        await DeleteQuestion(s, TestUser.Student(Author), question);

        Assert.False(await s.Db.LectureQuestions.AnyAsync());
    }

    [Fact]
    public async Task DeleteOwnReply_LeavesTheQuestionAndTheOtherReplies()
    {
        var s = await SeedAsync();
        var (question, teacherReply, classmateReply) = await QuestionWithRepliesAsync(s);
        var audit = new RecordingAudit();

        Assert.True(await DeleteReply(s, TestUser.Student(Classmate), classmateReply, audit));

        Assert.True(await s.Db.LectureQuestions.AnyAsync(q => q.Id == question));
        Assert.Equal(teacherReply, (await s.Db.LectureAnswers.AsNoTracking().SingleAsync()).Id);
        var row = Assert.Single(audit.Rows);
        Assert.Equal(DeleteMyLectureAnswerCommandHandler.Action, row.Action);
        Assert.Equal($"Id={classmateReply}", row.Details);
    }

    [Theory]
    [MemberData(nameof(NotTheAuthor))]
    public async Task SomeoneElsesQuestion_IsNotFound_AndNothingChanges(string who)
    {
        var s = await SeedAsync();
        var (question, _, _) = await QuestionWithRepliesAsync(s);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteQuestion(s, Someone(who), question));

        Assert.True(await s.Db.LectureQuestions.AnyAsync(q => q.Id == question));
        Assert.Equal(2, await s.Db.LectureAnswers.CountAsync());
    }

    [Theory]
    [InlineData("author")]
    [InlineData("instructor")]
    [InlineData("admin")]
    public async Task SomeoneElsesReply_IsNotFound_AndNothingChanges(string who)
    {
        var s = await SeedAsync();
        var (_, _, classmateReply) = await QuestionWithRepliesAsync(s);
        var user = who == "author" ? TestUser.Student(Author) : Someone(who);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReply(s, user, classmateReply));

        Assert.Equal(2, await s.Db.LectureAnswers.CountAsync());
    }

    [Fact]
    public async Task ARefundedAuthor_CannotDeleteTheirQuestionOrReply()
    {
        var s = await SeedAsync();
        var (question, _, _) = await QuestionWithRepliesAsync(s);
        var ownReply = new LectureAnswer(question, Author, "Author", false, "Found it, thanks.");
        s.Db.Add(ownReply);
        await s.Db.SaveChangesAsync();
        await RefundAuthorAsync(s);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteQuestion(s, TestUser.Student(Author), question));
        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReply(s, TestUser.Student(Author), ownReply.Id));

        Assert.True(await s.Db.LectureQuestions.AnyAsync(q => q.Id == question));
        Assert.Equal(3, await s.Db.LectureAnswers.CountAsync());
    }

    [Fact]
    public async Task DeletingAQuestionOrReplyTwice_IsNotFoundTheSecondTime()
    {
        var s = await SeedAsync();
        var (question, _, classmateReply) = await QuestionWithRepliesAsync(s);

        await DeleteReply(s, TestUser.Student(Classmate), classmateReply);
        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReply(s, TestUser.Student(Classmate), classmateReply));

        await DeleteQuestion(s, TestUser.Student(Author), question);
        await Assert.ThrowsAsync<NotFoundException>(() => DeleteQuestion(s, TestUser.Student(Author), question));
    }

    [Fact]
    public async Task AReplyUnderADeletedQuestion_IsNotFound()
    {
        var s = await SeedAsync();
        var (question, _, classmateReply) = await QuestionWithRepliesAsync(s);
        await DeleteQuestion(s, TestUser.Student(Author), question);

        await Assert.ThrowsAsync<NotFoundException>(() => DeleteReply(s, TestUser.Student(Classmate), classmateReply));
    }
}
