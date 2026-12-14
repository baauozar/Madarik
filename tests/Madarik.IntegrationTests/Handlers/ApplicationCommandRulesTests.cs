// Rules enforced by Application commands: safe video embeds, instructor ownership, unique category slugs (admin-on-admin rules: AdminOnAdminRulesTests).
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Instructors.Announcements;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ApplicationCommandRulesTests
{
    private static TestUser FakeUser(string userId, bool isAdmin = false)
        => new(userId, isAdmin ? AppRoles.Admin : AppRoles.Instructor) { Email = $"{userId}@test.local", DisplayName = "Test" };

    private sealed class NullNotifications : IRealtimeNotificationService
    {
        public List<string> Sent { get; } = [];
        public Task BroadcastToAdminsAsync(string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent.Add(eventType); return Task.CompletedTask; }
        public Task NotifyUserAsync(string applicationUserId, string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent.Add(applicationUserId); return Task.CompletedTask; }
        public Task NotifyUsersAsync(IReadOnlyList<string> applicationUserIds, string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent.AddRange(applicationUserIds); return Task.CompletedTask; }
    }

    private sealed class NoopLogger : IActivityLogger
    {
        public Task LogAsync(string a, string e, string i, string d, CancellationToken ct = default, string? u = null, string? m = null) => Task.CompletedTask;
        public Task StageAsync(string a, string e, string i, string d, CancellationToken ct = default, string? u = null, string? m = null) => Task.CompletedTask;
    }

    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Madarik_R6_{Guid.NewGuid():N}").Options);

    private static async Task<(AppDbContext Db, Course CourseB, CourseLecture LectureB)> SeedTwoInstructorsAsync()
    {
        var db = NewDb();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var a = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "user-a");
        var b = new InstructorProfile("B", "ب", "T", "ل", "B", "ن", "B", "ن", "/b.jpg", "user-b");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddRangeAsync(a, b);
        var courseB = new Course("Course B", "دورة ب", "course-b", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, b.Id, true, 0, 60, CourseStatus.Draft);
        await db.Courses.AddAsync(courseB);
        var section = new CourseSection(courseB.Id, "S", "ق", 1);
        await db.CourseSections.AddAsync(section);
        var lecture = new CourseLecture(section.Id, "L", "د", "05:00", 1, false);
        await db.CourseLectures.AddAsync(lecture);
        await db.SaveChangesAsync();
        return (db, courseB, lecture);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://vimeo.com/76979871", "https://player.vimeo.com/video/76979871")]
    [InlineData("https://player.vimeo.com/video/76979871", "https://player.vimeo.com/video/76979871")]
    public void VideoLinks_AreNormalizedToSafeEmbed(string input, string expected)
    {
        Assert.True(VideoEmbedAllowlist.TryNormalize(input, out var embed));
        Assert.Equal(expected, embed);
    }

    [Theory]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://evil.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=<script>")]
    [InlineData("https://vimeo.com/not-a-number")]
    public void VideoLinks_Unsafe_AreRejected(string input)
        => Assert.False(VideoEmbedAllowlist.TryNormalize(input, out _));

    [Fact]
    public async Task InstructorA_CannotUpdate_InstructorB_Lecture()
    {
        var (db, courseB, lectureB) = await SeedTwoInstructorsAsync();
        var handler = new UpdateCourseLectureCommandHandler(db, FakeUser("user-a"));
        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(
            new UpdateCourseLectureCommand(courseB.Id, lectureB.Id, "Hacked", "مخترق", "01:00", null, true, RowVersion: null),
            CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task InstructorA_CannotDelete_InstructorB_Announcement()
    {
        var (db, courseB, _) = await SeedTwoInstructorsAsync();
        var ann = new CourseAnnouncement(courseB.Id, "Title", "Content", false);
        await db.CourseAnnouncements.AddAsync(ann);
        await db.SaveChangesAsync();

        var userA = FakeUser("user-a");
        var handler = new DeleteCourseAnnouncementCommandHandler(db, userA, new ClassroomAccessService(db, userA));
        // Cross-user access is answered as not found, never as "forbidden", which would confirm the row exists.
        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(new DeleteCourseAnnouncementCommand(ann.Id), CancellationToken.None).AsTask());
        Assert.False((await db.CourseAnnouncements.FindAsync(ann.Id))!.IsDeleted);
    }

    [Fact]
    public async Task UpdateCategory_DuplicateSlug_IsBusinessRuleNotDbCrash()
    {
        await using var db = NewDb();
        var c1 = new Category("One", "واحد", "one");
        var c2 = new Category("Two", "اثنان", "two");
        await db.Categories.AddRangeAsync(c1, c2);
        await db.SaveChangesAsync();

        var handler = new UpdateCategoryCommandHandler(db);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            handler.Handle(new UpdateCategoryCommand(c2.Id, "Two", "اثنان", "one", RowVersion: null), CancellationToken.None).AsTask());
    }
}
