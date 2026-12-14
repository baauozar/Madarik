using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The most direct cross-user write had no test: an instructor reviewing a final-project submission in another instructor's
/// course. It is reported as not found (the house rule for cross-user access) and the submission is left untouched.
/// </summary>
public sealed class ProjectReviewOwnershipTests
{
    private static async Task<(AppDbContext Db, Guid SubmissionId)> ArrangeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Review_{Guid.NewGuid():N}").Options);
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.", 10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), owner.Id);
        var enrollment = new Enrollment("student", "Student", course.Id);
        var submission = new ProjectSubmission(enrollment.Id, "student", "Student", "https://github.com/student/project", null);
        db.AddRange(owner, course, enrollment, submission);
        await db.SaveChangesAsync();
        return (db, submission.Id);
    }

    private static ReviewProjectSubmissionCommandHandler Handler(AppDbContext db, string userId, CountingNotifications? notifications = null)
    {
        var user = TestUser.Instructor(userId);
        return new(db, user, new ClassroomAccessService(db, user), BlankUserDirectory.Instance, notifications ?? new CountingNotifications(), TestClock.New());
    }

    [Fact]
    public async Task AnotherInstructor_CannotReviewTheSubmission()
    {
        var (db, id) = await ArrangeAsync();

        await Assert.ThrowsAsync<NotFoundException>(async () =>
            await Handler(db, "someone-else").Handle(new ReviewProjectSubmissionCommand(id, SubmissionStatus.Approved, "ok"), default));

        Assert.Equal(SubmissionStatus.PendingReview, (await db.ProjectSubmissions.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task TheCoursesInstructor_CanReviewIt()
    {
        var (db, id) = await ArrangeAsync();

        Assert.True(await Handler(db, "owner").Handle(new ReviewProjectSubmissionCommand(id, SubmissionStatus.Approved, "Well done"), default));
        Assert.Equal(SubmissionStatus.Approved, (await db.ProjectSubmissions.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task ReviewingAnAlreadyDecidedSubmission_IsRefused_AndKeepsTheFirstDecision()
    {
        var (db, id) = await ArrangeAsync();
        var notifications = new CountingNotifications();
        Assert.True(await Handler(db, "owner", notifications).Handle(new ReviewProjectSubmissionCommand(id, SubmissionStatus.Approved, "Well done"), default));
        var sentAfterFirst = notifications.Sent;

        await Assert.ThrowsAsync<Madarik.Domain.Exceptions.BusinessRuleException>(async () =>
            await Handler(db, "owner", notifications).Handle(new ReviewProjectSubmissionCommand(id, SubmissionStatus.ChangesRequested, "Changed my mind"), default));

        var stored = await db.ProjectSubmissions.AsNoTracking().SingleAsync();
        Assert.Equal((SubmissionStatus.Approved, "Well done"), (stored.Status, stored.InstructorFeedback));
        Assert.Equal(sentAfterFirst, notifications.Sent);
    }

    [Theory]
    [InlineData(SubmissionStatus.Approved)]
    [InlineData(SubmissionStatus.ChangesRequested)]
    public void ADecidedSubmission_RefusesASecondReview_ANewSubmissionCanBeReviewed(SubmissionStatus first)
    {
        var submission = new ProjectSubmission(Guid.NewGuid(), "student", "Student", "https://github.com/student/project", null);
        submission.Review(first, "First decision", TestClock.NowUtc);

        Assert.Throws<Madarik.Domain.Exceptions.BusinessRuleException>(() => submission.Review(SubmissionStatus.Approved, "Again", TestClock.NowUtc));
        Assert.Equal(first, submission.Status);

        var resubmitted = new ProjectSubmission(submission.EnrollmentId, "student", "Student", "https://github.com/student/project-v2", null);
        resubmitted.Review(SubmissionStatus.Approved, "Good now", TestClock.NowUtc);
        Assert.Equal(SubmissionStatus.Approved, resubmitted.Status);
    }
}
