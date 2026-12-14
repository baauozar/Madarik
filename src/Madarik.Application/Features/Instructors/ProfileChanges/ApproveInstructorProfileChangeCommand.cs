using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <summary>
/// The admin approves an instructor's proposed profile text: it is copied onto the live profile (the photo and the
/// rating stay as they are) and the public cache is cleared. Two tokens, one save: the request's RowVersion (the
/// instructor resubmitted, or another admin decided) and the profile's EditVersion (an admin edited it directly); either
/// stale or missing refuses the approval, so the admin always approves the text they read. The profile's owner must
/// still hold the Instructor role and not be locked out, else the approval answers not found.
/// </summary>
public sealed record ApproveInstructorProfileChangeCommand(Guid RequestId, byte[]? RequestRowVersion, byte[]? ProfileRowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class ApproveInstructorProfileChangeCommandValidator : AbstractValidator<ApproveInstructorProfileChangeCommand>
{
    public ApproveInstructorProfileChangeCommandValidator() => RuleFor(x => x.RequestId).Id();
}

public sealed class ApproveInstructorProfileChangeCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActivityLogger activityLogger,
    IRealtimeNotificationService notifications,
    IUserDirectory userDirectory,
    IIdentityAccountAdminService accounts,
    IOptions<AppOptions> appOptions,
    TimeProvider clock) : ICommandHandler<ApproveInstructorProfileChangeCommand, bool>
{
    public const string Action = "ProfileChange.Approved";

    public async ValueTask<bool> Handle(ApproveInstructorProfileChangeCommand request, CancellationToken ct)
    {
        var (adminUserId, change, profile) = await ProfileChangeDecision.LoadAsync(dbContext, currentUser, request.RequestId, ct);

        // SEC-14: the role removal and the lock withdraw the proposal, but that runs after their own save and can fail;
        // the author is checked here as well. Refused with nothing written: the request stays Pending (Reject still works).
        if (profile.ApplicationUserId is not { Length: > 0 } ownerId
            || !await accounts.IsInRoleAsync(ownerId, AppRoles.Instructor, ct)
            || await accounts.IsLockedOutAsync(ownerId, ct))
            throw new NotFoundException(nameof(InstructorProfileChangeRequest), request.RequestId);

        dbContext.ExpectRowVersion(change, request.RequestRowVersion);
        dbContext.ExpectRowVersion(profile, request.ProfileRowVersion);

        change.Approve(adminUserId, clock.GetUtcNow().UtcDateTime);
        var text = change.ProposedText();
        profile.UpdateProfile(
            text.FullNameEn, text.FullNameAr, text.TitleEn, text.TitleAr,
            text.BioSummaryEn, text.BioSummaryAr, text.BioFullEn, text.BioFullAr,
            photoUrl: null);   // null keeps the current photo: it is not part of the review

        await activityLogger.StageAsync(Action, nameof(InstructorProfile), profile.Id.ToString(),
            $"Approved profile change {change.Id} for {text.FullNameEn}", ct);

        var notified = await ProfileChangeDecisionNotice.StageAsync(dbContext, userDirectory, appOptions.Value,
            ownerId, adminUserId, approved: true, reason: null, ct);

        await dbContext.SaveChangesAsync(ct);

        await ProfileChangeDecisionNotice.PushAsync(notifications, ownerId, notified, approved: true);
        return true;
    }
}
