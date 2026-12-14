using Madarik.Application.Features.Courses.Queries.GetCourseForReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The admin's course review page: the whole course in its order, whatever its status, with the normalised video links,
/// the submission date and last rejection reason from the activity log, and what changed since the last decision.
/// </summary>
public sealed class CourseReviewPageTests
{
    private static readonly DateTime Rejected = TestClock.NowUtc.AddDays(-3);
    private static readonly DateTime Submitted = TestClock.NowUtc.AddDays(-1);

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"ReviewPage_{Guid.NewGuid():N}").Options);

    private static Task<CourseForReviewDto> ReviewAsync(AppDbContext db, Guid courseId)
        => new GetCourseForReviewQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForReviewQuery(courseId), default).AsTask();

    private static (Category Category, InstructorProfile Instructor, Course Course) NewCourse(CourseStatus status)
    {
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("Sara", "سارة", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            25m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, status);
        return (category, instructor, course);
    }

    [Fact]
    public async Task TheReviewPage_ShowsSectionsLessonsQuizzesAndAttachments_InTheirOrder()
    {
        await using var db = NewDb();
        var (category, instructor, course) = NewCourse(CourseStatus.PendingReview);
        course.SetLearningRules(true, true, "Build a small web shop end to end.", "ابنِ متجراً صغيراً من البداية إلى النهاية.");
        var second = new CourseSection(course.Id, "S2", "ق2", 2);
        var first = new CourseSection(course.Id, "S1", "ق1", 1);
        var later = new CourseLecture(first.Id, "L2", "د2", "07:30", 2);
        var earlier = new CourseLecture(first.Id, "L1", "د1", "05:00", 1, isFreePreview: true);
        earlier.UpdateVideoUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        var other = new CourseLecture(second.Id, "L3", "د3", "03:00", 1);
        var quiz = new CourseQuiz(second.Id, "Quiz", "اختبار", 80);
        db.AddRange(category, instructor, course, second, first, later, earlier, other, quiz,
            new QuizQuestion(quiz.Id, "Q2", "س2", "a", "b", "c", "d", 0, 2),
            new QuizQuestion(quiz.Id, "Q1", "س1", "a", "b", "c", "d", 1, 1),
            new LectureAttachment(earlier.Id, "Slides", "الشرائح", "/uploads/slides.pdf", 2048));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var review = await ReviewAsync(db, course.Id);

        Assert.Equal(CourseStatus.PendingReview, review.Status);
        Assert.Equal((25m, "Engineering", "Sara", instructor.Id), (review.Price, review.CategoryNameEn, review.InstructorNameEn, review.InstructorProfileId));
        Assert.True(review.CapstoneEnabled);
        Assert.True(review.SequentialLectures);
        Assert.Equal(["S1", "S2"], review.Sections.Select(s => s.TitleEn));
        Assert.Equal(["L1", "L2"], review.Sections[0].Lessons.Select(l => l.TitleEn));
        Assert.Equal(3, review.LessonCount);

        var lesson = review.Sections[0].Lessons[0];
        Assert.True(lesson.IsFreePreview);
        Assert.StartsWith("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", lesson.VideoEmbedUrl);
        Assert.Equal("Slides", Assert.Single(lesson.Attachments).TitleEn);
        Assert.Null(review.Sections[0].Lessons[1].VideoEmbedUrl);

        Assert.Null(review.Sections[0].Quiz);
        var reviewQuiz = Assert.IsType<ReviewQuizDto>(review.Sections[1].Quiz);
        Assert.Equal((2, 80), (reviewQuiz.QuestionCount, reviewQuiz.PassingScorePercentage));
        Assert.Equal(["Q1", "Q2"], reviewQuiz.Questions.Select(q => q.QuestionTextEn));
    }

    [Theory]
    [InlineData(CourseStatus.Draft)]
    [InlineData(CourseStatus.Published)]
    [InlineData(CourseStatus.Archived)]
    public async Task TheReviewPage_OpensACourseInAnyStatus_WithNoSubmissionDateOutsideReview(CourseStatus status)
    {
        await using var db = NewDb();
        var (category, instructor, course) = NewCourse(status);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var review = await ReviewAsync(db, course.Id);

        Assert.Equal(status, review.Status);
        Assert.Null(review.SubmittedAtUtc);
        Assert.Empty(review.Sections);
    }

    [Fact]
    public async Task AResubmittedCourse_ShowsWhenItWasSubmitted_TheLastRejectionReason_AndWhatChangedSince()
    {
        await using var db = NewDb();
        var (category, instructor, course) = NewCourse(CourseStatus.PendingReview);
        var section = new CourseSection(course.Id, "S1", "ق1", 1) { CreatedAtUtc = Rejected.AddDays(-5) };
        var untouched = new CourseLecture(section.Id, "Old", "قديم", "05:00", 1) { CreatedAtUtc = Rejected.AddDays(-5) };
        var edited = new CourseLecture(section.Id, "Edited", "معدّل", "05:00", 2)
        {
            CreatedAtUtc = Rejected.AddDays(-5),
            LastModifiedAtUtc = Rejected.AddHours(2)
        };
        var added = new CourseLecture(section.Id, "New", "جديد", "05:00", 3) { CreatedAtUtc = Rejected.AddHours(5) };
        var id = course.Id.ToString();
        db.AddRange(category, instructor, course, section, untouched, edited, added,
            new AdminAuditLog("admin-id", "admin@academy.test", "CourseStatus->Draft", "Course", id,
                "Status changed to Draft — Notes: The second lesson has no sound.", occurredAtUtc: Rejected),
            new AdminAuditLog("owner", "owner@academy.test", "Course.Updated", "Course", id,
                "Course | Status: Draft → PendingReview", occurredAtUtc: Submitted),
            new AdminAuditLog("admin-id", "admin@academy.test", "CourseStatus->Draft", "Course", Guid.NewGuid().ToString(),
                "Status changed to Draft — Notes: Another course entirely.", occurredAtUtc: Submitted.AddHours(1)));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var review = await ReviewAsync(db, course.Id);

        Assert.Equal(Submitted, review.SubmittedAtUtc);
        Assert.Equal(Rejected, review.LastReviewedAtUtc);
        Assert.Equal("The second lesson has no sound.", review.LastRejectionReason);
        Assert.Equal(
            [("Old", false), ("Edited", true), ("New", true)],
            review.Sections[0].Lessons.Select(l => (l.TitleEn, l.ChangedSinceLastReview)));
        Assert.False(review.Sections[0].ChangedSinceLastReview);
    }

    [Fact]
    public async Task ACourseNeverReviewed_FlagsNothingAsChanged_AndHasNoRejectionReason()
    {
        await using var db = NewDb();
        var (category, instructor, course) = NewCourse(CourseStatus.PendingReview);
        var section = new CourseSection(course.Id, "S1", "ق1", 1);
        db.AddRange(category, instructor, course, section, new CourseLecture(section.Id, "L1", "د1", "05:00", 1));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var review = await ReviewAsync(db, course.Id);

        Assert.Null(review.LastReviewedAtUtc);
        Assert.Null(review.LastRejectionReason);
        Assert.NotNull(review.SubmittedAtUtc);
        Assert.False(review.Sections[0].Lessons[0].ChangedSinceLastReview);
    }
}
