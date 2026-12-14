// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.Domain.Constants;
using Mediator;

namespace Madarik.Application.Features.Admin;

public sealed record SetUserLockoutCommand(string UserId, bool Lock) : ICommand<UserAccountResult>;

public sealed class SetUserLockoutCommandValidator : AbstractValidator<SetUserLockoutCommand>
{
    public SetUserLockoutCommandValidator() => RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
}

public sealed class SetUserLockoutCommandHandler(
    IIdentityAccountAdminService accounts,
    ICurrentUser currentUser,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    IActivityLogger activityLogger,
    TimeProvider clock,
    ISignInAttemptCounter attempts,
    IAppDbContext dbContext) : ICommandHandler<SetUserLockoutCommand, UserAccountResult>
{
    public const int LockDays = 30;

    public async ValueTask<UserAccountResult> Handle(SetUserLockoutCommand request, CancellationToken ct)
    {
        // Resolved first, then compared: an id typed in another letter case finds the same account.
        var target = await accounts.FindAsync(request.UserId, ct);
        if (target is null)
            return UserAccountResult.Of(UserAccountOutcome.NotFound);

        if (string.Equals(target.UserId, currentUser.UserId, StringComparison.Ordinal))
            return UserAccountResult.Of(UserAccountOutcome.ProtectedAccount, target.Email);

        // Another admin is locked only after losing the Admin role; unlocking one (after failed sign-ins) is allowed.
        if (request.Lock && await accounts.IsInRoleAsync(target.UserId, AppRoles.Admin, ct))
            return UserAccountResult.Of(UserAccountOutcome.AdminAccount, target.Email);

        var until = request.Lock ? clock.GetUtcNow().AddDays(LockDays) : (DateTimeOffset?)null;
        IdentityUserSummary? user;
        try
        {
            user = await accounts.SetLockoutAsync(target.UserId, until, ct);
        }
        catch (IdentityChangePartlySavedException partly)
        {
            // The lock (or unlock) is in effect, a later step was not saved: audited and cut like a full one, reported
            // as a failure so the admin retries (which finishes it).
            await EndSessionsAndAuditAsync(request.Lock, partly.User, $" (partly saved: {partly.SavedSteps})");
            return UserAccountResult.Of(UserAccountOutcome.NotSaved, partly.User.Email);
        }
        catch (IdentityChangeRefusedException)
        {
            // Not saved: no session cutoff and no audit row claiming a lock or unlock.
            return UserAccountResult.Of(UserAccountOutcome.NotSaved, target.Email);
        }
        if (user is null)
            return UserAccountResult.Of(UserAccountOutcome.NotFound);

        await EndSessionsAndAuditAsync(request.Lock, user, string.Empty);
        // A locked account's profile proposal must not go live on a later approval. Only after a full save: after a
        // partial one the context may still hold the account change Identity refused, and the admin's retry ends here.
        if (request.Lock)
            await dbContext.WithdrawPendingProfileChangeAsync(user.UserId, CancellationToken.None);
        return UserAccountResult.Of(UserAccountOutcome.Done, user.Email);
    }

    /// <summary>Saved: runs even if the admin's request is cancelled now.</summary>
    private async Task EndSessionsAndAuditAsync(bool locked, IdentityUserSummary user, string note)
    {
        // Every session that started before now ends at once. Unlocking does not touch sessions: the lock itself blocks any new sign-in until it is lifted.
        // The cutoff is taken after the lock is saved: a sign-in that slipped in while it was being saved is ended too.
        if (locked)
        {
            sessions.EndSessionsStartedBefore(user.UserId, clock.GetUtcNow(), SessionEndReason.Locked);
            await liveSessions.EndLiveSessionsAsync(user.UserId, CancellationToken.None);
        }
        else
        {
            // Unlocking also lifts the site's own pauses on the account: its address at sign-in, its second-factor codes
            // and its security-page checks. Without this an administrator could not let a paused owner back in.
            await attempts.ResetAsync(SignInAttemptKeys.Email(user.Email), CancellationToken.None);
            await attempts.ResetAsync(SignInAttemptKeys.SecondFactor(user.UserId), CancellationToken.None);
            await attempts.ResetAsync(SignInAttemptKeys.SecurityCheck(user.UserId), CancellationToken.None);
        }

        await activityLogger.LogAsync(locked ? "LockUserAccount" : "UnlockUserAccount", "ApplicationUser", user.UserId,
            $"{(locked ? "Locked" : "Unlocked")} account {user.Email}{note}", CancellationToken.None);
    }
}

// ═══════════ Permanent delete ═══════════
