using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Persistence.Interceptors;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>The "instructor" badge in the lounge used to go to any account with the Instructor role, even a student in someone else's course.</summary>
public sealed class CourseChatCommandTests
{
    private static TestUser User(string id, params string[] roles) => new(id, roles) { Email = $"{id}@test.local", DisplayName = id };

    private static async Task<(AppDbContext Db, Guid CourseId)> SeedAsync(TimeProvider? clock = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Chat_{Guid.NewGuid():N}");
        // With a clock, messages get their send time from the interceptor as in production; without one, every
        // CreatedAtUtc stays default.
        if (clock is not null)
            options.AddInterceptors(new AuditAndOutboxInterceptor(new HttpContextAccessor(), clock));
        var db = new AppDbContext(options.Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", "/o.jpg", "owner");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, owner, course,
            new Enrollment("other-instructor", "Other", course.Id), // an instructor elsewhere, enrolled here as a student
            new Enrollment("sara", "Sara Ali", course.Id));
        await db.SaveChangesAsync();
        return (db, course.Id);
    }

    private sealed class Names : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(userId == "sara" ? ("Sara Ali", "سارة علي") : (userId, null));
    }

    private static SendCourseChatMessageCommandHandler Handler(AppDbContext db, TestUser user)
        => new(db, new ClassroomAccessService(db, user), new Names());

    // Long polling: the HTTP-context user of this invocation is nobody (or someone else). Only the hub's principal counts.
    private static SendCourseChatMessageCommandHandler HandlerWithoutRequestUser(AppDbContext db)
    {
        var nobody = new TestUser("", []);
        return new(db, new ClassroomAccessService(db, nobody), new Names());
    }

    [Fact]
    public async Task InstructorEnrolledAsStudent_GetsNoInstructorBadge_ButTheOwnerDoes()
    {
        var (db, courseId) = await SeedAsync();

        var asStudent = await Handler(db, User("other-instructor", AppRoles.Instructor))
            .Handle(new SendCourseChatMessageCommand(courseId, "other-instructor", "hello", false), default);
        var asOwner = await Handler(db, User("owner", AppRoles.Instructor))
            .Handle(new SendCourseChatMessageCommand(courseId, "owner", "welcome", false), default);

        Assert.False(asStudent.IsInstructor);
        Assert.True(asOwner.IsInstructor);
    }

    [Fact]
    public async Task Outsider_CannotPost()
    {
        var (db, courseId) = await SeedAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => Handler(db, User("stranger", AppRoles.Student))
            .Handle(new SendCourseChatMessageCommand(courseId, "stranger", "hi", false), default).AsTask());
    }

    [Theory]
    [InlineData(false, "Sara Ali")]
    [InlineData(true, "سارة علي")]
    public async Task WithoutARequestUser_TheMessageCarriesTheSendersOwnName(bool arabic, string expected)
    {
        var (db, courseId) = await SeedAsync();

        var sent = await HandlerWithoutRequestUser(db).Handle(new SendCourseChatMessageCommand(courseId, "sara", "hello", arabic), default);

        Assert.Equal(expected, sent.SenderName);
        var stored = await db.CourseChatMessages.AsNoTracking().SingleAsync();
        Assert.Equal((sent.Id, expected), (stored.Id, stored.SenderName));
    }

    [Fact]
    public async Task AnAdminFromTheHubPrincipal_CanPostWithoutEnrolment_AndGetsTheBadge()
    {
        var (db, courseId) = await SeedAsync();

        var sent = await HandlerWithoutRequestUser(db)
            .Handle(new SendCourseChatMessageCommand(courseId, "admin", "notice", false, SenderIsAdmin: true), default);

        Assert.True(sent.IsInstructor);
        await Assert.ThrowsAsync<NotFoundException>(() => HandlerWithoutRequestUser(db)
            .Handle(new SendCourseChatMessageCommand(courseId, "admin", "notice", false, SenderIsAdmin: false), default).AsTask());
    }

    [Fact]
    public async Task History_CarriesEachMessagesId_InTheOrderTheyWereSent()
    {
        // Send order is the send time. Two messages stamped with one instant would fall back to the id, and UUID v7 is
        // random inside one millisecond, so the clock moves between sends as a real one does.
        var clock = TestClock.New();
        var (db, courseId) = await SeedAsync(clock);
        var handler = HandlerWithoutRequestUser(db);
        var first = await handler.Handle(new SendCourseChatMessageCommand(courseId, "sara", "one", false), default);
        clock.Advance(TimeSpan.FromSeconds(1));
        var second = await handler.Handle(new SendCourseChatMessageCommand(courseId, "sara", "two", false), default);

        var history = await new Madarik.Application.Features.Classroom.Queries.GetCourseChatHistoryQueryHandler(db,
                new ClassroomAccessService(db, new TestUser("", [])))
            .Handle(new Madarik.Application.Features.Classroom.Queries.GetCourseChatHistoryQuery("sara", courseId), default);

        Assert.Equal([first.Id, second.Id], history.Select(m => m.Id));
    }
}
