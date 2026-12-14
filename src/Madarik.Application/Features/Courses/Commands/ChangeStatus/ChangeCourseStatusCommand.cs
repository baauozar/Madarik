using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Courses.Commands.ChangeStatus;

/// <summary>
/// Changing a course's status (admin only): the quality gate on publishing, review notes for the instructor,
/// the activity log, and a real-time notice to the instructor. This used to be spread inside Admin CoursesController.
/// </summary>
/// <param name="RowVersion">The course's EditVersion the admin's page was rendered with: a decision on content the instructor
/// changed after that is refused like a stale edit form.</param>
public sealed record ChangeCourseStatusCommand(Guid CourseId, CourseStatus NewStatus, string? ReviewNotes, byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class ChangeCourseStatusCommandValidator : AbstractValidator<ChangeCourseStatusCommand>
{
    /// <summary>A rejection (back to draft) needs a reason the instructor reads in their course list.</summary>
    public const int MinRejectionReasonLength = 5;

    public ChangeCourseStatusCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.NewStatus).IsInEnum();
        RuleFor(x => x.ReviewNotes!).MaximumLength(2000).When(x => x.ReviewNotes is not null);
        RuleFor(x => (x.ReviewNotes ?? string.Empty).Trim())
            .MinimumLength(MinRejectionReasonLength)
            .OverridePropertyName(nameof(ChangeCourseStatusCommand.ReviewNotes))
            .When(x => x.NewStatus == CourseStatus.Draft)
            .WithText("Val_RejectionReason", "A rejection reason of at least {0} characters is required.", MinRejectionReasonLength);
    }
}

public sealed class ChangeCourseStatusCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActivityLogger activityLogger,
    IRealtimeNotificationService notifications,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions) : ICommandHandler<ChangeCourseStatusCommand, bool>
{
    /// <summary>The activity-log action of an admin decision; the review page reads the last one back.</summary>
    internal const string DecisionActionPrefix = "CourseStatus->";

    /// <summary>Separates the review notes in the decision's log details; the review page reads a rejection reason after it.</summary>
    internal const string NotesSeparator = " — Notes: ";

    public async ValueTask<bool> Handle(ChangeCourseStatusCommand request, CancellationToken ct)
    {
        if (!currentUser.IsInRole(AppRoles.Admin))
            throw new UnauthorizedAccessException("Only administrators can change course publication status.");

        var course = await dbContext.Courses
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);

        dbContext.ExpectRowVersion(course, request.RowVersion);
        course.ChangeStatusByAdmin(request.NewStatus); // the quality gate is inside the entity
        if (!string.IsNullOrWhiteSpace(request.ReviewNotes))
            course.SetAdminReviewNotes(request.ReviewNotes);

        await activityLogger.StageAsync(
            DecisionActionPrefix + request.NewStatus,
            nameof(Course),
            course.Id.ToString(),
            string.IsNullOrWhiteSpace(request.ReviewNotes)
                ? $"Status changed to {request.NewStatus}"
                : $"Status changed to {request.NewStatus}{NotesSeparator}{request.ReviewNotes.Trim()}",
            ct);

        var instructorUserId = course.InstructorProfile?.ApplicationUserId;
        var notifyInstructor = !string.IsNullOrWhiteSpace(instructorUserId) && instructorUserId != currentUser.UserId;
        var messageEn = StatusMessage(request.NewStatus, course.TitleEn, arabic: false);
        var messageAr = StatusMessage(request.NewStatus, course.TitleAr, arabic: true);

        // An email to the instructor in their saved language (saved with the change in the same transaction through the Outbox): an offline instructor used to not know about the rejection.
        if (notifyInstructor)
        {
            var email = await userDirectory.GetEmailAsync(instructorUserId!, ct);
            if (!string.IsNullOrWhiteSpace(email))
            {
                var ar = await userDirectory.PrefersArabicAsync(email, ct) ?? false;
                var notes = string.IsNullOrWhiteSpace(request.ReviewNotes) ? null : request.ReviewNotes.Trim();
                var body = ar ? messageAr : messageEn;
                if (notes is not null)
                    body += (ar ? " ملاحظات المراجعة: " : " Review notes: ") + notes;
                await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildGenericNotificationEmail(
                    email,
                    ar ? $"حالة دورتك: {course.TitleAr}" : $"Your course status: {course.TitleEn}",
                    eyebrow: ar ? "مراجعة الدورة" : "Course review",
                    heading: ar ? "تغيّرت حالة دورتك" : "Your course status changed",
                    bodyText: body,
                    ctaLabel: ar ? "فتح دوراتي" : "Open my courses",
                    ctaUrl: appOptions.Value.BuildAbsoluteUrl("/instructor/courses", ar),
                    isArabic: ar), ct);
            }
        }

        if (notifyInstructor)
            NoticeInbox.Add(dbContext, instructorUserId!, "CourseStatusChanged", messageEn, messageAr, "/instructor/courses");

        await dbContext.SaveChangesAsync(ct);

        if (notifyInstructor)
            await notifications.NotifyUserAsync(instructorUserId!, "CourseStatusChanged", messageEn, messageAr, ct);

        return true;
    }

    private static string StatusMessage(CourseStatus status, string title, bool arabic) => (status, arabic) switch
    {
        (CourseStatus.Published, true) => $"نُشرت دورتك «{title}».",
        (CourseStatus.Published, false) => $"Your course \"{title}\" is now published.",
        (CourseStatus.Draft, true) => $"أُعيدت دورتك «{title}» إلى المسودة. اقرأ ملاحظات المراجعة في قائمة دوراتك.",
        (CourseStatus.Draft, false) => $"Your course \"{title}\" was returned to draft. Read the review notes in your course list.",
        (CourseStatus.Archived, true) => $"أُرشفت دورتك «{title}».",
        (CourseStatus.Archived, false) => $"Your course \"{title}\" was archived.",
        (_, true) => $"تغيّرت حالة دورتك «{title}».",
        _ => $"The status of your course \"{title}\" changed."
    };
}
