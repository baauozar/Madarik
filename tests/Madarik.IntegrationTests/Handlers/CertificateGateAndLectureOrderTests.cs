// The certificate waits for every section quiz and is issued when the last one is passed; lecture reordering is owner-only.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class CertificateGateAndLectureOrderTests
{
    private static TestUser FakeUser(string userId) => new(userId, AppRoles.Student) { Email = $"{userId}@test.local", DisplayName = "Test" };

    private sealed class FakeDirectory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>(("Test", "اختبار"));
    }

    [Fact]
    public async Task Certificate_WaitsForQuiz_ThenIssuesWhenQuizPassed()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"R19_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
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
        var quiz = new CourseQuiz(section.Id, "Q", "ا", 70);
        await db.CourseQuizzes.AddAsync(quiz);
        await db.QuizQuestions.AddAsync(new QuizQuestion(quiz.Id, "2+2?", "٢+٢؟", "3", "4", "5", "6", 1));
        var enrollment = new Enrollment("student", "Student", course.Id);
        await db.Enrollments.AddAsync(enrollment);
        // watched the whole 5-minute lecture: a first beat, then three beats a minute apart (120 s each, capped at 300)
        var watch = new LectureWatchProgress(enrollment.Id, lecture.Id);
        var t0 = TestClock.NowUtc.AddMinutes(-10);
        watch.RecordBeat(0, 0, t0, 300);
        for (var i = 1; i <= 3; i++)
            watch.RecordBeat(120, 100 * i, t0.AddMinutes(i), 300);
        await db.LectureWatchProgress.AddAsync(watch);
        await db.SaveChangesAsync();

        var access = new ClassroomAccessService(db, FakeUser("student"));
        var complete = await new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(
            new CompleteLectureCommand("student", "student@test.local", enrollment.Id, lecture.Id, 300), CancellationToken.None);

        Assert.True(complete.AwaitingQuizzes);
        Assert.Equal(99, complete.ProgressPercentage);
        Assert.False((await db.Enrollments.AsNoTracking().SingleAsync()).IsCompleted);

        var quizHandler = new SubmitQuizAttemptCommandHandler(db, access,
            Options.Create(new ClassroomOptions()), TestCompletion.For(db), TestClock.New(), UnlimitedThrottle.Instance);

        var failed = await quizHandler.Handle(new SubmitQuizAttemptCommand(quiz.Id, "student", new Dictionary<Guid, int>()), CancellationToken.None);
        Assert.False(failed.Passed);
        Assert.False(failed.CourseCompleted);

        var questionId = (await db.QuizQuestions.AsNoTracking().SingleAsync()).Id;
        var passed = await quizHandler.Handle(new SubmitQuizAttemptCommand(quiz.Id, "student", new Dictionary<Guid, int> { [questionId] = 1 }), CancellationToken.None);

        Assert.True(passed.Passed);
        Assert.True(passed.CourseCompleted);
        var final = await db.Enrollments.AsNoTracking().SingleAsync();
        Assert.True(final.IsCompleted);
        Assert.False(string.IsNullOrWhiteSpace(final.CertificateVerificationCode));

        // Audit R9: the inbox keeps "certificate ready" for the student, in both languages, linking to the certificates page.
        var notice = Assert.Single(await db.UserNotices.AsNoTracking().ToListAsync());
        Assert.Equal(("student", "CertificateReady", "/student/certificates"), (notice.RecipientUserId, notice.Kind, notice.LinkPath));
        Assert.Equal("Your certificate for \"Course\" is ready.", notice.TextEn);
        Assert.Equal("شهادتك في دورة «دورة» جاهزة.", notice.TextAr);
    }

    private static TestUser OwnerUser(string userId) => new(userId, AppRoles.Instructor) { Email = null, DisplayName = "I" };

    [Fact]
    public async Task MoveLecture_SwapsOrder_AndOnlyOwnerCanMove()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"R19m_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "owner");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddAsync(instructor);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Draft);
        await db.Courses.AddAsync(course);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        await db.CourseSections.AddAsync(section);
        var first = new CourseLecture(section.Id, "First", "أولى", "05:00", 1, false);
        var second = new CourseLecture(section.Id, "Second", "ثانية", "05:00", 2, false);
        await db.CourseLectures.AddRangeAsync(first, second);
        await db.SaveChangesAsync();

        var moved = await new MoveLessonCommandHandler(db, OwnerUser("owner"))
            .Handle(new MoveLessonCommand(second.Id, MoveDirection.Up, null), CancellationToken.None);
        Assert.True(moved);
        var order = await db.CourseLectures.AsNoTracking().OrderBy(l => l.DisplayOrder).Select(l => l.TitleEn).ToListAsync();
        Assert.Equal("Second", order[0]);

        var edge = await new MoveLessonCommandHandler(db, OwnerUser("owner"))
            .Handle(new MoveLessonCommand(second.Id, MoveDirection.Up, null), CancellationToken.None);
        Assert.False(edge);

        var denied = false;
        try { await new MoveLessonCommandHandler(db, OwnerUser("intruder")).Handle(new MoveLessonCommand(first.Id, MoveDirection.Up, null), CancellationToken.None); }
        catch (Madarik.Application.Common.Exceptions.NotFoundException) { denied = true; }
        Assert.True(denied);
    }
}
