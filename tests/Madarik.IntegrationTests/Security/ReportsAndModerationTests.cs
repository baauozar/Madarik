using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Application.Features.Reports;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// who may see an item may report it once; admins moderate everything, a course's own instructor its lounge; anyone
/// else is told "not found". Hiding keeps the row and shows nothing of the text.
/// </summary>
public sealed class ReportsAndModerationTests
{
    private const string Sara = "sara";          // enrolled in the course, wrote the comment
    private const string Omar = "omar";          // enrolled in the course
    private const string Stranger = "stranger";  // not enrolled
    private const string Owner = "owner";        // the course's instructor
    private const string OtherInstructor = "other-instructor";

    private sealed class NoopLogger : IActivityLogger
    {
        public List<string> Actions { get; } = [];
        public Task LogAsync(string a, string e, string i, string d, CancellationToken ct = default, string? u = null, string? m = null) => Task.CompletedTask;
        public Task StageAsync(string a, string e, string i, string d, CancellationToken ct = default, string? u = null, string? m = null) { Actions.Add(a); return Task.CompletedTask; }
    }

    private sealed class LoungeFeed : ICourseLoungeModeration
    {
        public List<(Guid CourseId, Guid MessageId)> Hidden { get; } = [];
        public Task MessageHiddenAsync(Guid courseId, Guid messageId, CancellationToken ct = default) { Hidden.Add((courseId, messageId)); return Task.CompletedTask; }
    }

    private sealed class SeatThrottle(int seats) : IRequestThrottle
    {
        private readonly HashSet<string> _held = [];
        public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
            => Task.FromResult(new ThrottleResult(_held.Count < seats && _held.Add(key), window));
        public Task ReleaseAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> IsHeldAsync(string key, CancellationToken ct = default) => Task.FromResult(_held.Contains(key));
    }

    private const string Refunded = "refunded";  // was enrolled; the refund soft-deleted the enrolment

    private sealed record Seeded(AppDbContext Db, Course Course, CourseChatRoomMessage SarasMessage, BlogComment SarasComment, string DatabaseName)
    {
        public CourseLecture Lesson { get; init; } = null!;
    }

    private static async Task<Seeded> SeedAsync()
    {
        var databaseName = $"Reports_{Guid.NewGuid():N}";
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(databaseName).Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("Lina", "لينا", "T", "ل", "B", "ن", "B", "ن", null, Owner);
        var other = new InstructorProfile("Omar", "عمر", "T", "ل", "B", "ن", "B", "ن", null, OtherInstructor);
        var course = new Course("C", "د", "c", "Valid description.", "وصف صالح للدورة.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, owner.Id, status: CourseStatus.Published);
        var message = new CourseChatRoomMessage(course.Id, Sara, "Sara", "buy cheap followers here", false);
        var post = new BlogPost("P", "م", "p", "e", "م", "<p>x</p>", "<p>x</p>", "/c.jpg", category.Id, "Author");
        var comment = new BlogComment(post.Id, "Sara", "sara@academy.test", "spam spam", isApproved: true);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lesson = new CourseLecture(section.Id, "Variables", "المتغيرات", "05:00", 1);
        var refunded = new Enrollment(Refunded, course.Id);
        db.AddRange(category, owner, other, course, message, post, comment, section, lesson, refunded,
            new Enrollment(Sara, course.Id), new Enrollment(Omar, course.Id));
        await db.SaveChangesAsync();
        db.Enrollments.Remove(refunded);
        await db.SaveChangesAsync();
        return new Seeded(db, course, message, comment, databaseName) { Lesson = lesson };
    }

    private static TestUser Student(string id) => TestUser.Student(id);

    private static ReportContentCommandHandler Reporter(AppDbContext db, TestUser user, IRequestThrottle? throttle = null)
        => new(db, user, new ClassroomAccessService(db, user), throttle ?? UnlimitedThrottle.Instance, TestClock.New());

    private static ReportContentCommand LessonReport(Guid lessonId, ReportReason reason = ReportReason.DoesNotPlay)
        => new(ReportTarget.Lesson, lessonId, reason, "Rights issue on the player");

    private static ReportContentCommand Lounge(Guid id) => new(ReportTarget.LoungeMessage, id, ReportReason.Spam, "  advertising  ");

    [Fact]
    public async Task AC14_1_AReport_IsStoredOnce_HowEverManyTimesItIsSent()
    {
        var s = await SeedAsync();

        Assert.Equal(ReportOutcome.Reported, await Reporter(s.Db, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default));
        Assert.Equal(ReportOutcome.AlreadyReported, await Reporter(s.Db, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default));

        var report = Assert.Single(await s.Db.ContentReports.ToListAsync());
        Assert.Equal("advertising", report.Note);
        Assert.Equal(s.Course.Id, report.CourseId);
    }

    [Fact]
    public async Task AC14_1_NobodyReportsTheirOwnMessage()
    {
        var s = await SeedAsync();

        Assert.Equal(ReportOutcome.OwnContent, await Reporter(s.Db, Student(Sara)).Handle(Lounge(s.SarasMessage.Id), default));
        Assert.Equal(ReportOutcome.OwnContent, await Reporter(s.Db, Student(Sara)).Handle(
            new ReportContentCommand(ReportTarget.BlogComment, s.SarasComment.Id, ReportReason.Other, null), default));
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Fact]
    public async Task AC14_2_SomeoneNotInTheCourse_ReportingALoungeMessage_IsToldNotFound()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Reporter(s.Db, Student(Stranger)).Handle(Lounge(s.SarasMessage.Id), default).AsTask());
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Fact]
    public async Task AC14_4_ReportsAreLimitedPerAccountPerHour()
    {
        var s = await SeedAsync();
        var throttle = new SeatThrottle(seats: 0);

        Assert.Equal(ReportOutcome.TooMany, await Reporter(s.Db, Student(Omar), throttle).Handle(Lounge(s.SarasMessage.Id), default));
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Fact]
    public async Task AC14_3_AnotherInstructor_SeesNoReport_AndCannotDismissOrHide()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default);
        var other = TestUser.Instructor(OtherInstructor);

        var list = await new GetOpenReportsQueryHandler(s.Db, other).Handle(new GetOpenReportsQuery(), default);
        Assert.Empty(list.Items);
        await Assert.ThrowsAsync<NotFoundException>(() => new DismissReportsCommandHandler(s.Db, other, new NoopLogger(), TestClock.New())
            .Handle(new DismissReportsCommand(ReportTarget.LoungeMessage, s.SarasMessage.Id), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() => new HideReportedContentCommandHandler(s.Db, other, new NoopLogger(), TestClock.New(), new LoungeFeed())
            .Handle(new HideReportedContentCommand(ReportTarget.LoungeMessage, s.SarasMessage.Id), default).AsTask());
        Assert.False((await s.Db.CourseChatMessages.AsNoTracking().SingleAsync()).IsHiddenByModerator);
    }

    [Fact]
    public async Task AC14_4_AStudent_SeesNoReports()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default);

        Assert.Empty((await new GetOpenReportsQueryHandler(s.Db, Student(Sara)).Handle(new GetOpenReportsQuery(), default)).Items);
        Assert.Equal(0, await new GetOpenReportCountQueryHandler(s.Db, Student(Sara)).Handle(new GetOpenReportCountQuery(), default));
    }

    [Fact]
    public async Task AC14_3_TheCoursesInstructor_HidesALoungeMessage_ForEveryone_AndTheRowStays()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default);
        var owner = TestUser.Instructor(Owner);

        var list = await new GetOpenReportsQueryHandler(s.Db, owner).Handle(new GetOpenReportsQuery(), default);
        var row = Assert.Single(list.Items);
        Assert.Equal(1, row.ReporterCount);
        Assert.Equal("buy cheap followers here", row.Excerpt);
        var log = new NoopLogger();
        var lounge = new LoungeFeed();

        await new HideReportedContentCommandHandler(s.Db, owner, log, TestClock.New(), lounge)
            .Handle(new HideReportedContentCommand(ReportTarget.LoungeMessage, s.SarasMessage.Id), default);

        Assert.Equal([(s.Course.Id, s.SarasMessage.Id)], lounge.Hidden);

        Assert.Equal(["Report.ContentHidden"], log.Actions);
        Assert.Equal(ReportStatus.ContentHidden, (await s.Db.ContentReports.AsNoTracking().SingleAsync()).Status);
        var history = await new GetCourseChatHistoryQueryHandler(s.Db, new ClassroomAccessService(s.Db, Student(Omar)))
            .Handle(new GetCourseChatHistoryQuery(Omar, s.Course.Id), default);
        var shown = Assert.Single(history);
        Assert.True(shown.IsHiddenByModerator);
        Assert.Equal(string.Empty, shown.MessageText);
    }

    [Fact]
    public async Task AC14_3_TheInstructor_CannotModerateBlogComments_AnAdminCan()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(new ReportContentCommand(ReportTarget.BlogComment, s.SarasComment.Id, ReportReason.Spam, null), default);

        Assert.Empty((await new GetOpenReportsQueryHandler(s.Db, TestUser.Instructor(Owner)).Handle(new GetOpenReportsQuery(), default)).Items);

        await new DismissReportsCommandHandler(s.Db, TestUser.Admin(), new NoopLogger(), TestClock.New())
            .Handle(new DismissReportsCommand(ReportTarget.BlogComment, s.SarasComment.Id), default);

        Assert.Equal(ReportStatus.Dismissed, (await s.Db.ContentReports.AsNoTracking().SingleAsync()).Status);
        Assert.False((await s.Db.BlogComments.AsNoTracking().SingleAsync()).IsHiddenByModerator);
        Assert.Equal(0, await new GetOpenReportCountQueryHandler(s.Db, TestUser.Admin()).Handle(new GetOpenReportCountQuery(), default));
    }

    private sealed class FailingSaves : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new DbUpdateException("the database refused the save");
    }

    [Fact]
    public async Task AFailedSave_ThatLeftNoReport_IsNotReportedAsAlreadyReported()
    {
        var s = await SeedAsync();
        await using var failing = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(s.DatabaseName).AddInterceptors(new FailingSaves()).Options);

        await Assert.ThrowsAsync<DbUpdateException>(() => Reporter(failing, Student(Omar)).Handle(Lounge(s.SarasMessage.Id), default).AsTask());
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Fact]
    public async Task AC14_5_AnEnrolledStudent_ReportsALesson_AndARepeatIsAcceptedSilently()
    {
        var s = await SeedAsync();

        Assert.Equal(ReportOutcome.Reported, await Reporter(s.Db, Student(Omar)).Handle(LessonReport(s.Lesson.Id), default));
        Assert.Equal(ReportOutcome.AlreadyReported, await Reporter(s.Db, Student(Omar)).Handle(LessonReport(s.Lesson.Id, ReportReason.WrongVideo), default));

        var report = Assert.Single(await s.Db.ContentReports.ToListAsync());
        Assert.Equal(ReportReason.DoesNotPlay, report.Reason);
        Assert.Equal(s.Course.Id, report.CourseId);
    }

    [Theory]
    [InlineData(Stranger)]
    [InlineData(Refunded)]
    public async Task AC14_5_SomeoneNotEnrolled_ReportingALesson_IsToldNotFound(string userId)
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Reporter(s.Db, Student(userId)).Handle(LessonReport(s.Lesson.Id), default).AsTask());
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Fact]
    public async Task AC14_5_TheCoursesOwnInstructor_AndAMissingLesson_AreToldNotFound()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Reporter(s.Db, TestUser.Instructor(Owner)).Handle(LessonReport(s.Lesson.Id), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() => Reporter(s.Db, Student(Omar)).Handle(LessonReport(Guid.NewGuid()), default).AsTask());
        Assert.Empty(await s.Db.ContentReports.ToListAsync());
    }

    [Theory]
    [InlineData(ReportTarget.Lesson, ReportReason.DoesNotPlay, true)]
    [InlineData(ReportTarget.Lesson, ReportReason.WrongVideo, true)]
    [InlineData(ReportTarget.Lesson, ReportReason.Other, true)]
    [InlineData(ReportTarget.Lesson, ReportReason.Spam, false)]
    [InlineData(ReportTarget.BlogComment, ReportReason.DoesNotPlay, false)]
    [InlineData(ReportTarget.LoungeMessage, ReportReason.WrongVideo, false)]
    public void AC14_5_EachTarget_OffersItsOwnReasons(ReportTarget target, ReportReason reason, bool valid)
        => Assert.Equal(valid, new ReportContentCommandValidator().Validate(new ReportContentCommand(target, Guid.NewGuid(), reason, null)).IsValid);

    [Fact]
    public void AC14_5_ALesson_IsNeverHidden()
        => Assert.False(new HideReportedContentCommandValidator().Validate(new HideReportedContentCommand(ReportTarget.Lesson, Guid.NewGuid())).IsValid);

    [Fact]
    public async Task AC14_5_TheCoursesInstructor_ResolvesLessonReports_AnotherInstructorIsToldNotFound()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(LessonReport(s.Lesson.Id), default);
        await Reporter(s.Db, Student(Sara)).Handle(LessonReport(s.Lesson.Id, ReportReason.WrongVideo), default);

        var other = TestUser.Instructor(OtherInstructor);
        Assert.Empty((await new GetOpenReportsQueryHandler(s.Db, other).Handle(new GetOpenReportsQuery(), default)).Items);
        await Assert.ThrowsAsync<NotFoundException>(() => new ResolveLessonReportsCommandHandler(s.Db, other, new NoopLogger(), TestClock.New())
            .Handle(new ResolveLessonReportsCommand(s.Lesson.Id), default).AsTask());

        var owner = TestUser.Instructor(Owner);
        var row = Assert.Single((await new GetOpenReportsQueryHandler(s.Db, owner).Handle(new GetOpenReportsQuery(), default)).Items);
        Assert.Equal(ReportTarget.Lesson, row.Target);
        Assert.Equal(2, row.ReporterCount);
        Assert.Equal("المتغيرات", row.LessonTitleAr);
        Assert.Equal("C", row.PlaceEn);
        var log = new NoopLogger();

        await new ResolveLessonReportsCommandHandler(s.Db, owner, log, TestClock.New()).Handle(new ResolveLessonReportsCommand(s.Lesson.Id), default);

        Assert.Equal(["Report.Resolved"], log.Actions);
        Assert.All(await s.Db.ContentReports.AsNoTracking().ToListAsync(), r => Assert.Equal(ReportStatus.Resolved, r.Status));
        Assert.Equal(0, await new GetOpenReportCountQueryHandler(s.Db, owner).Handle(new GetOpenReportCountQuery(), default));
        Assert.NotNull(await s.Db.CourseLectures.AsNoTracking().SingleOrDefaultAsync(l => l.Id == s.Lesson.Id));   // the lesson stays
    }

    [Fact]
    public async Task AC14_5_AfterResolve_TheVideoCanBeReportedAgain_OnTheSameRow()
    {
        var s = await SeedAsync();
        await Reporter(s.Db, Student(Omar)).Handle(LessonReport(s.Lesson.Id), default);
        await new ResolveLessonReportsCommandHandler(s.Db, TestUser.Admin(), new NoopLogger(), TestClock.New())
            .Handle(new ResolveLessonReportsCommand(s.Lesson.Id), default);

        Assert.Equal(ReportOutcome.Reported, await Reporter(s.Db, Student(Omar)).Handle(LessonReport(s.Lesson.Id, ReportReason.WrongVideo), default));

        var report = Assert.Single(await s.Db.ContentReports.AsNoTracking().ToListAsync());
        Assert.Equal(ReportStatus.Open, report.Status);
        Assert.Equal(ReportReason.WrongVideo, report.Reason);
    }

    [Fact]
    public void HidingABlogComment_ClearsThePublicCache_ReportingAndDismissingDoNot()
    {
        Assert.True(typeof(Madarik.Application.Common.Caching.IInvalidatesPublicCache).IsAssignableFrom(typeof(HideReportedContentCommand)));
        Assert.False(typeof(Madarik.Application.Common.Caching.IInvalidatesPublicCache).IsAssignableFrom(typeof(ReportContentCommand)));
    }
}
