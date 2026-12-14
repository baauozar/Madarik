using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>every live notice to one person is also stored for that person, and only they can read or change it.</summary>
public sealed class NoticeInboxTests
{
    private const string Sara = "sara";
    private const string Omar = "omar";

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Inbox_{Guid.NewGuid():N}").Options);

    private static UserNotice Notice(string to, string? link = "/student/dashboard", Guid? courseId = null)
        => new(to, "CourseAnnouncement", "Hello", "مرحباً", link, courseId);

    [Fact]
    public async Task AC15_1_AnAnswerToAQuestion_IsStoredForItsAuthorOnly()
    {
        await using var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("Lina", "لينا", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
        var course = new Course("C", "د", "c", "Valid description.", "وصف صالح للدورة.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, owner.Id, status: CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lesson = new CourseLecture(section.Id, "L", "د", "05:00", 1);
        var question = new LectureQuestion(lesson.Id, Sara, "Sara", 10, "Why is this so?");
        db.AddRange(category, owner, course, section, lesson, question, new Enrollment(Sara, course.Id));
        await db.SaveChangesAsync();
        var live = new CountingNotifications();

        await new ReplyLectureQuestionCommandHandler(db, new Madarik.Application.Common.Security.ClassroomAccessService(db, TestUser.Instructor("instructor")), live)
            .Handle(new ReplyLectureQuestionCommand(question.Id, "instructor", "Lina", "Because of this."), default);

        var stored = Assert.Single(await db.UserNotices.ToListAsync());
        Assert.Equal(Sara, stored.RecipientUserId);
        Assert.Equal("QuestionAnswered", stored.Kind);
        Assert.Equal($"/student/classroom/c/{lesson.Id}", stored.LinkPath);
        Assert.Equal(1, live.Sent);
    }

    [Fact]
    public async Task AC15_2_TheMenu_ShowsTheNewest30_AndTheRealUnreadCount()
    {
        await using var db = NewDb();
        for (var i = 0; i < 120; i++)
            db.UserNotices.Add(Notice(Sara));
        db.UserNotices.Add(Notice(Omar));
        await db.SaveChangesAsync();

        var menu = await new GetMyNoticeMenuQueryHandler(db, TestUser.Student(Sara)).Handle(new GetMyNoticeMenuQuery(), default);

        Assert.Equal(30, menu.Latest.Count);
        Assert.Equal(120, menu.UnreadCount);
    }

    [Fact]
    public async Task AC15_3_MarkAllAsRead_NeverTouchesAnotherUsersNotices()
    {
        await using var db = NewDb();
        db.UserNotices.AddRange(Notice(Sara), Notice(Sara), Notice(Omar));
        await db.SaveChangesAsync();

        Assert.Equal(2, await new MarkAllNoticesReadCommandHandler(db, TestUser.Student(Sara), TestClock.New()).Handle(new MarkAllNoticesReadCommand(), default));

        Assert.Equal(0, (await new GetMyNoticeMenuQueryHandler(db, TestUser.Student(Sara)).Handle(new GetMyNoticeMenuQuery(), default)).UnreadCount);
        Assert.Equal(1, (await new GetMyNoticeMenuQueryHandler(db, TestUser.Student(Omar)).Handle(new GetMyNoticeMenuQuery(), default)).UnreadCount);
    }

    [Fact]
    public async Task AC15_4_OpeningAnotherUsersNotice_IsNotFound_AndLeavesItUnread()
    {
        await using var db = NewDb();
        var omars = Notice(Omar);
        db.UserNotices.Add(omars);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new OpenNoticeCommandHandler(db, TestUser.Student(Sara), TestClock.New()).Handle(new OpenNoticeCommand(omars.Id), default).AsTask());

        Assert.Null((await db.UserNotices.AsNoTracking().SingleAsync()).ReadAtUtc);
    }

    [Fact]
    public async Task AC15_2_OpeningANotice_MarksItRead_AndAGoneCourseOpensTheDashboard()
    {
        await using var db = NewDb();
        var live = Notice(Sara, "/student/classroom/gone", courseId: Guid.NewGuid());
        var plain = Notice(Sara, "/student/certificates");
        db.UserNotices.AddRange(live, plain);
        await db.SaveChangesAsync();
        var open = new OpenNoticeCommandHandler(db, TestUser.Student(Sara), TestClock.New());

        Assert.Null(await open.Handle(new OpenNoticeCommand(live.Id), default));
        Assert.Equal("/student/certificates", await open.Handle(new OpenNoticeCommand(plain.Id), default));
        Assert.All(await db.UserNotices.AsNoTracking().ToListAsync(), n => Assert.NotNull(n.ReadAtUtc));
    }

    [Theory]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("javascript:alert(1)")]
    public void ANoticeLink_IsAlwaysSiteRelative(string link)
        => Assert.Null(Notice(Sara, link).LinkPath);
}
