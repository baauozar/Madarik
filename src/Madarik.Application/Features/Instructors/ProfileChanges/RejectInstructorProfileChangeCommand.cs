using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <summary>
/// The admin rejects an instructor's proposed profile text with a reason the instructor reads. Nothing public changes,
/// so the public cache is not cleared. The request's RowVersion is checked (a resubmit since the page loaded refuses it).
/// </summary>
public sealed record RejectInstructorProfileChangeCommand(Guid RequestId, string Reason, byte[]? RequestRowVersion) : ICommand<bool>;

public sealed class RejectInstructorProfileChangeCommandValidator : AbstractValidator<RejectInstructorProfileChangeCommand>
{
    public const int MinReasonLength = 5;
    public const int MaxReasonLength = InstructorProfileLimits.RejectionReasonMax;

    public RejectInstructorProfileChangeCommandValidator()
    {
        RuleFor(x => x.RequestId).Id();
        RuleFor(x => (x.Reason ?? string.Empty).Trim())
            .MinimumLength(MinReasonLength)
            .OverridePropertyName(nameof(RejectInstructorProfileChangeCommand.Reason))
            .WithText("Val_RejectionReason", "A rejection reason of at least {0} characters is required.", MinReasonLength);
        // The instructor reads the reason in the email and on their profile page (SEC-16).
        RuleFor(x => x.Reason).MaximumLength(MaxReasonLength).NoBidiControls();
    }
}

public sealed class RejectInstructorProfileChangeCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActivityLogger activityLogger,
    IRealtimeNotificationService notifications,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions,
    TimeProvider clock) : ICommandHandler<RejectInstructorProfileChangeCommand, bool>
{
    public const string Action = "ProfileChange.Rejected";

    public async ValueTask<bool> Handle(RejectInstructorProfileChangeCommand request, CancellationToken ct)
    {
        var (adminUserId, change, profile) = await ProfileChangeDecision.LoadAsync(dbContext, currentUser, request.RequestId, ct);

        dbContext.ExpectRowVersion(change, request.RequestRowVersion);
        var reason = request.Reason.Trim();
        change.Reject(adminUserId, reason, clock.GetUtcNow().UtcDateTime);

        await activityLogger.StageAsync(Action, nameof(InstructorProfile), profile.Id.ToString(),
            $"Rejected profile change {change.Id} for {profile.FullNameEn}", ct);

        var notified = await ProfileChangeDecisionNotice.StageAsync(dbContext, userDirectory, appOptions.Value,
            profile.ApplicationUserId, adminUserId, approved: false, reason, ct);

        await dbContext.SaveChangesAsync(ct);

        await ProfileChangeDecisionNotice.PushAsync(notifications, profile.ApplicationUserId, notified, approved: false);
        return true;
    }
}
