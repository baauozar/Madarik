// What students and visitors get back from the classroom, certificate and order handlers.
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses;
using Madarik.Application.Features.Student;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ClassroomAndStudentQueryTests
{
    // The non-admin here has no role at all.
    private static TestUser FakeUser(string userId, bool isAdmin = false)
        => new(userId, isAdmin ? [AppRoles.Admin] : []) { Email = $"{userId}@test.local", DisplayName = "Test" };

    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Madarik_ClassroomQueries_{Guid.NewGuid():N}").Options);

    private static async Task<(AppDbContext Db, Course Course, CourseLecture Lecture)> SeedCourseAsync()
    {
        var db = NewDb();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddAsync(instructor);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        await db.CourseSections.AddAsync(section);
        var lecture = new CourseLecture(section.Id, "L", "د", "05:00", 1, false);
        await db.CourseLectures.AddAsync(lecture);
        await db.SaveChangesAsync();
        return (db, course, lecture);
    }

    [Fact]
    public async Task Attachment_OutsiderSeesTheSameAsMissing_EnrolledGetsTheLink()
    {
        var (db, course, lecture) = await SeedCourseAsync();
        var attachment = new LectureAttachment(lecture.Id, "Slides", "شرائح", "https://cdn.example.com/s.pdf");
        await db.LectureAttachments.AddAsync(attachment);
        await db.Enrollments.AddAsync(new Enrollment("enrolled", "Enrolled Student", course.Id));
        await db.SaveChangesAsync();

        async Task<string?> AsUser(string userId, Guid id)
        {
            var user = FakeUser(userId);
            return await new GetAttachmentForDownloadQueryHandler(db, user, new ClassroomAccessService(db, user))
                .Handle(new GetAttachmentForDownloadQuery(id), CancellationToken.None);
        }

        Assert.Null(await AsUser("outsider", attachment.Id));
        Assert.Null(await AsUser("enrolled", Guid.NewGuid()));
        Assert.Equal("https://cdn.example.com/s.pdf", await AsUser("enrolled", attachment.Id));
    }

    /// <summary>SEC-04: the announcements query checks the classroom itself instead of trusting the caller.</summary>
    [Fact]
    public async Task ClassroomAnnouncements_AnOutsiderGetsNotFound_EnrolledInstructorAndAdminReadThem()
    {
        var (db, course, _) = await SeedCourseAsync();
        await db.CourseAnnouncements.AddAsync(new CourseAnnouncement(course.Id, "Welcome", "First week plan"));
        await db.Enrollments.AddAsync(new Enrollment("enrolled", "Enrolled Student", course.Id));
        await db.SaveChangesAsync();

        Task<IReadOnlyList<CourseAnnouncementBannerDto>> AsUser(TestUser user)
            => new GetClassroomAnnouncementsQueryHandler(db, user, new ClassroomAccessService(db, user))
                .Handle(new GetClassroomAnnouncementsQuery(course.Id), CancellationToken.None).AsTask();

        await Assert.ThrowsAsync<Madarik.Application.Common.Exceptions.NotFoundException>(() => AsUser(FakeUser("outsider")));
        Assert.Single(await AsUser(FakeUser("enrolled")));
        Assert.Single(await AsUser(TestUser.Instructor("inst")));
        Assert.Single(await AsUser(FakeUser("admin", isAdmin: true)));
    }

    [Fact]
    public async Task Heartbeat_UpdatesTheResumePositionOfACompletedLecture()
    {
        var (db, course, lecture) = await SeedCourseAsync();
        var enrollment = new Enrollment("student", "Student", course.Id);
        await db.Enrollments.AddAsync(enrollment);
        await db.LectureCompletions.AddAsync(new LectureCompletion(enrollment.Id, lecture.Id, 30));
        await db.SaveChangesAsync();

        // The position is only for resuming; the watch evidence (played seconds) lives in LectureWatchProgress.
        var handler = new SaveVideoHeartbeatCommandHandler(db, new ClassroomAccessService(db, FakeUser("student")), TestClock.New());
        await handler.Handle(new SaveVideoHeartbeatCommand(enrollment.Id, lecture.Id, "student", 150, 20), CancellationToken.None);

        var saved = await db.LectureCompletions.AsNoTracking().SingleAsync();
        Assert.Equal(150, saved.LastWatchedSecond);
    }

    [Fact]
    public async Task VerifyCertificate_UnknownCode_ReturnsSameShape_NotFound()
    {
        var (db, _, _) = await SeedCourseAsync();
        var handler = new VerifyCertificateQueryHandler(db, Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.test" }));

        var unknown = await handler.Handle(new VerifyCertificateQuery(" abc-123 "), CancellationToken.None);
        var empty = await handler.Handle(new VerifyCertificateQuery(null), CancellationToken.None);

        Assert.False(unknown.IsFound);
        Assert.Equal("ABC-123", unknown.VerificationCode);
        Assert.Equal("https://madarik.test/verify/ABC-123", unknown.VerificationUrl);
        Assert.False(empty.IsFound);
        Assert.Equal("N/A", empty.VerificationCode);
    }

    [Fact]
    public async Task MyOrders_OnlyReturnsCurrentUsersOrders()
    {
        var (db, course, _) = await SeedCourseAsync();
        await db.Orders.AddAsync(new Order("me", course.Id, 10m, "me@test.local"));
        await db.Orders.AddAsync(new Order("someone-else", course.Id, 10m, "x@test.local"));
        await db.SaveChangesAsync();

        var mine = await new GetMyOrdersQueryHandler(db, FakeUser("me"))
            .Handle(new GetMyOrdersQuery(), CancellationToken.None);

        Assert.Single(mine);
    }
}
