// Per-course learning rules: lectures that open in order, and a capstone project that exists only when the course asks for one.
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Classroom.Queries;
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

public sealed class CourseLearningRulesTests
{
    private const string Student = "student";

    private static TestUser FakeUser(string userId) => new(userId, AppRoles.Student) { Email = $"{userId}@test.local", DisplayName = "Test" };

    private sealed record Seeded(AppDbContext Db, Course Course, CourseLecture First, CourseLecture Second, Enrollment Enrollment);

    private static async Task<Seeded> SeedAsync(bool sequential, bool capstone)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"LearningRules_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        course.SetLearningRules(sequential, capstone,
            capstone ? "Build a small service and submit the repository." : null,
            capstone ? "ابنِ خدمة صغيرة وسلّم المستودع." : null);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var first = new CourseLecture(section.Id, "One", "الأولى", "05:00", 1, false);
        var second = new CourseLecture(section.Id, "Two", "الثانية", "05:00", 2, false);
        var enrollment = new Enrollment(Student, "Student", course.Id);
        db.AddRange(category, instructor, course, section, first, second, enrollment);
        await db.SaveChangesAsync();
        return new Seeded(db, course, first, second, enrollment);
    }

    private static GetClassroomQueryHandler Classroom(AppDbContext db) => new(
        db, new ClassroomAccessService(db, FakeUser(Student)), Options.Create(new ClassroomOptions()), TestClock.New());

    [Fact]
    public async Task SequentialCourse_LocksLaterLectures_AndOpensTheFirstUnfinishedOneInstead()
    {
        var s = await SeedAsync(sequential: true, capstone: false);

        var view = await Classroom(s.Db).Handle(new GetClassroomQuery(Student, "course", s.Second.Id), CancellationToken.None);

        Assert.True(view.RequestedLectureLocked);
        Assert.Equal(s.First.Id, view.ActiveLecture!.Id);
        var lectures = view.Sections.SelectMany(x => x.Lectures).ToList();
        Assert.False(lectures.Single(l => l.Id == s.First.Id).IsLocked);
        Assert.True(lectures.Single(l => l.Id == s.Second.Id).IsLocked);
    }

    [Fact]
    public async Task SequentialCourse_RefusesToCompleteALockedLecture()
    {
        var s = await SeedAsync(sequential: true, capstone: false);
        var handler = new CompleteLectureCommandHandler(s.Db, new ClassroomAccessService(s.Db, FakeUser(Student)), TestCompletion.For(s.Db));

        await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(
            new CompleteLectureCommand(Student, "student@test.local", s.Enrollment.Id, s.Second.Id, 300), CancellationToken.None).AsTask());
        Assert.False(await s.Db.LectureCompletions.AnyAsync());
    }

    [Fact]
    public async Task FreeOrderCourse_OpensAnyLecture()
    {
        var s = await SeedAsync(sequential: false, capstone: false);

        var view = await Classroom(s.Db).Handle(new GetClassroomQuery(Student, "course", s.Second.Id), CancellationToken.None);

        Assert.False(view.RequestedLectureLocked);
        Assert.Equal(s.Second.Id, view.ActiveLecture!.Id);
        Assert.DoesNotContain(view.Sections.SelectMany(x => x.Lectures), l => l.IsLocked);
    }

    [Fact]
    public async Task CourseWithoutCapstone_RefusesASubmission_AndHidesThePanel()
    {
        var s = await SeedAsync(sequential: false, capstone: false);
        var handler = new SubmitProjectRepositoryCommandHandler(s.Db, new ClassroomAccessService(s.Db, FakeUser(Student)), UnlimitedThrottle.Instance);

        await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(
            new SubmitProjectRepositoryCommand(s.Enrollment.Id, Student, "Student", "https://github.com/me/app", null), CancellationToken.None).AsTask());
        var view = await Classroom(s.Db).Handle(new GetClassroomQuery(Student, "course"), CancellationToken.None);
        Assert.False(view.CapstoneEnabled);
        Assert.False(view.CanSubmitProject);
    }

    [Fact]
    public async Task Capstone_AcceptsOneSubmissionAtATime()
    {
        var s = await SeedAsync(sequential: false, capstone: true);
        var handler = new SubmitProjectRepositoryCommandHandler(s.Db, new ClassroomAccessService(s.Db, FakeUser(Student)), UnlimitedThrottle.Instance);
        var submit = new SubmitProjectRepositoryCommand(s.Enrollment.Id, Student, "Student", "https://github.com/me/app", null);

        await handler.Handle(submit, CancellationToken.None);
        await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(submit, CancellationToken.None).AsTask());

        Assert.Equal(1, await s.Db.ProjectSubmissions.CountAsync());
        var view = await Classroom(s.Db).Handle(new GetClassroomQuery(Student, "course"), CancellationToken.None);
        Assert.Equal(SubmissionStatus.PendingReview, view.LatestProjectSubmission!.Status);
        Assert.False(view.CanSubmitProject);
        Assert.Equal("Build a small service and submit the repository.", view.CapstoneBriefEn);
    }

    /// <summary>
    /// A double click posts twice before the first save lands (the submit-once guard loads after first paint): the
    /// second post finds the first still holding the enrolment's lock and is refused, so only one submission waits.
    /// </summary>
    [Fact]
    public async Task Capstone_ASecondPostWhileTheFirstIsSaving_IsRefused()
    {
        var s = await SeedAsync(sequential: false, capstone: true);
        var throttle = new Madarik.Infrastructure.Caching.DistributedRequestThrottle(
            new Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache(
                Options.Create(new Microsoft.Extensions.Caching.Memory.MemoryDistributedCacheOptions())),
            TestClock.New(), Microsoft.Extensions.Logging.Abstractions.NullLogger<Madarik.Infrastructure.Caching.DistributedRequestThrottle>.Instance);
        // The first post is in flight: it holds the lock and has not saved yet.
        Assert.True((await throttle.TryAcquireAsync(SubmitProjectRepositoryCommandHandler.LockKey(s.Enrollment.Id), TimeSpan.FromSeconds(15))).Acquired);
        var handler = new SubmitProjectRepositoryCommandHandler(s.Db, new ClassroomAccessService(s.Db, FakeUser(Student)), throttle);

        var refused = await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(
            new SubmitProjectRepositoryCommand(s.Enrollment.Id, Student, "Student", "https://github.com/me/app", null), CancellationToken.None).AsTask());

        // Its own answer ("already being submitted"), not the "still under review" one for a real pending submission.
        Assert.Equal(SubmitProjectRepositoryCommandHandler.AlreadyBeingSubmittedEn, refused.MessageEn);
        Assert.Equal(SubmitProjectRepositoryCommandHandler.AlreadyBeingSubmittedAr, refused.MessageAr);
        Assert.DoesNotContain("review", refused.MessageEn, StringComparison.OrdinalIgnoreCase);
        Assert.False(await s.Db.ProjectSubmissions.AnyAsync());
    }

    [Fact]
    public void Capstone_NeedsABriefInBothLanguages()
    {
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid());

        Assert.Throws<BusinessRuleException>(() => course.SetLearningRules(false, true, "English only brief here.", null));
    }
}
