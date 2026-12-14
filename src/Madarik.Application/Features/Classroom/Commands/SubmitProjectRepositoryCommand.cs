using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record SubmitProjectRepositoryCommand(
    Guid EnrollmentId,
    string StudentUserId,
    string StudentName,
    string GitHubRepositoryUrl,
    string? StudentNotes) : ICommand<Guid>;

public sealed class SubmitProjectRepositoryCommandValidator : AbstractValidator<SubmitProjectRepositoryCommand>
{
    public SubmitProjectRepositoryCommandValidator(IOptions<ClassroomOptions> options)
    {
        var allowedHosts = options.Value.AllowedRepositoryHosts ?? ["github.com", "gitlab.com"];

        RuleFor(x => x.EnrollmentId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.StudentNotes!).MaximumLength(1500);
        RuleFor(x => x.GitHubRepositoryUrl)
            .NotEmpty()
            .MaximumLength(500)
            .Must(url => IsSafeAllowedHttpsRepoUrl(url, allowedHosts))
            .WithText("Val_RepoUrl", "Repository URL must use https://, contain no credentials, and belong to an allowed host (github.com, gitlab.com).");
    }

    public static bool IsSafeAllowedHttpsRepoUrl(string? url, string[] allowedHosts)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 500)
            return false;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;

        // 3.4 Require https, reject userinfo (e.g. https://user:pass@github.com), and require host in allowlist
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;

        if (string.IsNullOrWhiteSpace(uri.AbsolutePath) || uri.AbsolutePath == "/")
            return false;

        return allowedHosts.Any(h => string.Equals(uri.Host, h.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class SubmitProjectRepositoryCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IRequestThrottle throttle)
    : ICommandHandler<SubmitProjectRepositoryCommand, Guid>
{
    private static readonly TimeSpan SubmissionLock = TimeSpan.FromSeconds(15);

    // The answer to the second post of a double click: the first is still saving, nothing is wrong with the project.
    public const string AlreadyBeingSubmittedEn = "Your final project is already being submitted. Wait a moment, then reload the page.";
    public const string AlreadyBeingSubmittedAr = "مشروعك النهائي قيد الإرسال الآن. انتظر لحظة ثم حدّث الصفحة.";

    /// <summary>The throttle key held while one enrolment's final project is being submitted.</summary>
    public static string LockKey(Guid enrollmentId) => $"project-submit:{enrollmentId:N}";

    public async ValueTask<Guid> Handle(SubmitProjectRepositoryCommand request, CancellationToken ct)
    {
        // 3.1 Verify enrollment belongs to StudentUserId
        var enrollment = await classroomAccess.EnsureEnrolledByEnrollmentAsync(
            request.StudentUserId,
            request.EnrollmentId,
            expectedLectureId: null,
            ct);

        // One submission at a time per enrolment: the "one under review" check below reads before it writes, so two
        // posts of a double click (the page's submit-once guard loads after first paint) both passed it and left two
        // submissions waiting for review. The same per-key lock as the quiz.
        var lockKey = LockKey(enrollment.Id);
        var held = await throttle.TryLockAsync(lockKey, SubmissionLock, ct);
        if (!held.Acquired)
            throw new BusinessRuleException(AlreadyBeingSubmittedEn, AlreadyBeingSubmittedAr);
        try
        {
            return await SubmitAsync(request, enrollment, ct);
        }
        finally
        {
            await throttle.ReleaseAsync(lockKey, held.Holder, CancellationToken.None);
        }
    }

    private async Task<Guid> SubmitAsync(SubmitProjectRepositoryCommand request, Enrollment enrollment, CancellationToken ct)
    {
        var capstoneEnabled = await dbContext.Courses.AsNoTracking()
            .Where(c => c.Id == enrollment.CourseId)
            .Select(c => c.CapstoneEnabled)
            .FirstOrDefaultAsync(ct);
        if (!capstoneEnabled)
            throw new BusinessRuleException(
                "This course has no final project.",
                "هذه الدورة ليس لها مشروع نهائي.");

        // One submission under review at a time, and no submission after acceptance: a new one is accepted only after a change request.
        var latestStatus = await dbContext.ProjectSubmissions.AsNoTracking()
            .Where(p => p.EnrollmentId == enrollment.Id)
            .OrderByDescending(p => p.SubmittedAtUtc)
            .Select(p => (SubmissionStatus?)p.Status)
            .FirstOrDefaultAsync(ct);
        if (latestStatus == SubmissionStatus.Approved)
            throw new BusinessRuleException(
                "Your final project is already approved.",
                "اعتُمد مشروعك النهائي بالفعل.");
        if (latestStatus == SubmissionStatus.PendingReview)
            throw new BusinessRuleException(
                "Your last submission is still under review. You can resubmit once the instructor asks for changes.",
                "تسليمك الأخير ما زال قيد المراجعة. يمكنك إعادة التسليم بعد أن يطلب المدرّس تعديلات.");

        var submission = new ProjectSubmission(
            enrollment.Id,
            request.StudentUserId,
            request.StudentName,
            request.GitHubRepositoryUrl.Trim(),
            request.StudentNotes);

        await dbContext.ProjectSubmissions.AddAsync(submission, ct);
        await dbContext.SaveChangesAsync(ct);
        return submission.Id;
    }
}

public sealed record ReviewProjectSubmissionCommand(
    Guid SubmissionId,
    SubmissionStatus NewStatus,
    // Empty = a default text in the student's language.
    string? Feedback) : ICommand<bool>;

public sealed class ReviewProjectSubmissionCommandValidator : AbstractValidator<ReviewProjectSubmissionCommand>
{
    public ReviewProjectSubmissionCommandValidator()
    {
        RuleFor(x => x.SubmissionId).NotEqual(Guid.Empty);
        RuleFor(x => x.NewStatus).IsInEnum().NotEqual(SubmissionStatus.PendingReview); // a review is an acceptance or a change request
        RuleFor(x => x.Feedback).MaximumLength(2000);
    }
}

public sealed class ReviewProjectSubmissionCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess,
    IUserDirectory userDirectory,
    IRealtimeNotificationService notifications,
    TimeProvider clock)
    : ICommandHandler<ReviewProjectSubmissionCommand, bool>
{
    public async ValueTask<bool> Handle(ReviewProjectSubmissionCommand request, CancellationToken ct)
    {
        var submission = await dbContext.ProjectSubmissions
            .Include(p => p.Enrollment)
                .ThenInclude(e => e!.Course)
            .FirstOrDefaultAsync(p => p.Id == request.SubmissionId, ct);

        if (submission is null || submission.Enrollment is null)
            throw new NotFoundException(nameof(ProjectSubmission), request.SubmissionId);

        // 3.1 Verify caller is THAT course's instructor or Admin
        await classroomAccess.EnsureCourseInstructorAsync(
            currentUser.UserId ?? string.Empty,
            submission.Enrollment.CourseId,
            ct);

        // Notify the student: an email through the Outbox (saved in the same transaction) + a real-time notification
        var approved = request.NewStatus == SubmissionStatus.Approved;
        var courseTitle = submission.Enrollment.Course?.TitleEn ?? "Course";
        var studentEmail = await userDirectory.GetEmailAsync(submission.StudentUserId, ct);
        // In the student's saved language, not the instructor's.
        var ar = !string.IsNullOrWhiteSpace(studentEmail) && (await userDirectory.PrefersArabicAsync(studentEmail, ct) ?? false);
        var feedback = string.IsNullOrWhiteSpace(request.Feedback)
            ? (approved, ar) switch
            {
                (true, true) => "اعتمد المدرّس مشروعك.",
                (true, false) => "Approved by your instructor.",
                (false, true) => "راجع التعديلات المطلوبة ثم أعد التسليم.",
                (false, false) => "Please review the requested changes and resubmit."
            }
            : request.Feedback.Trim();

        submission.Review(request.NewStatus, feedback, clock.GetUtcNow().UtcDateTime);

        if (!string.IsNullOrWhiteSpace(studentEmail))
        {
            var title = ar ? submission.Enrollment.Course?.TitleAr ?? courseTitle : courseTitle;
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildGenericNotificationEmail(
                studentEmail,
                ar ? $"مراجعة المشروع النهائي: {title}" : $"Your final project review: {title}",
                eyebrow: ar ? "مراجعة المشروع النهائي" : "Final project review",
                heading: approved
                    ? (ar ? "اعتُمد مشروعك" : "Your project was approved")
                    : (ar ? "مطلوب تعديلات على مشروعك" : "Changes requested on your project"),
                bodyText: feedback,
                ctaLabel: ar ? "فتح المستودع" : "Open repository",
                ctaUrl: submission.GitHubRepositoryUrl,
                isArabic: ar), ct);
        }

        var courseTitleAr = submission.Enrollment.Course?.TitleAr ?? courseTitle;
        var noticeEn = approved ? $"Your project for {courseTitle} was approved." : $"Changes requested on your {courseTitle} project.";
        var noticeAr = approved ? $"اعتُمد مشروعك في «{courseTitleAr}»." : $"طُلبت تعديلات على مشروعك في «{courseTitleAr}».";
        var course = submission.Enrollment.Course;
        NoticeInbox.Add(dbContext, submission.StudentUserId, "ProjectReviewed", noticeEn, noticeAr,
            course is null ? null : $"/student/classroom/{course.Slug}", course?.Id);

        await dbContext.SaveChangesAsync(ct);

        await notifications.NotifyUserAsync(submission.StudentUserId, "ProjectReviewed", noticeEn, noticeAr, ct);
        return true;
    }
}
