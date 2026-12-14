// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Mediator;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// The user lost the authenticator device and the recovery codes: they sign in with the password, then enable it again from /account/security.
/// Not for your own account, and not for another admin (remove the Admin role first).
/// </summary>
public sealed record ResetUserTwoFactorCommand(string UserId) : ICommand<UserAccountResult>;

public sealed class ResetUserTwoFactorCommandValidator : AbstractValidator<ResetUserTwoFactorCommand>
{
    public ResetUserTwoFactorCommandValidator() => RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
}

/// <remarks>
/// Every session of the user ends at once (whoever lost the device may not be the only one holding a session), and the
/// login page tells them they were signed out everywhere.
/// </remarks>
public sealed class ResetUserTwoFactorCommandHandler(
    IIdentityAccountAdminService accounts,
    ICurrentUser currentUser,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    IActivityLogger activityLogger,
    TimeProvider clock) : ICommandHandler<ResetUserTwoFactorCommand, UserAccountResult>
{
    public async ValueTask<UserAccountResult> Handle(ResetUserTwoFactorCommand request, CancellationToken ct)
    {
        // Resolved first, then compared: an id typed in another letter case finds the same account.
        var target = await accounts.FindAsync(request.UserId, ct);
        if (target is null)
            return UserAccountResult.Of(UserAccountOutcome.NotFound);

        // Your own 2FA is turned off from /account/security, which asks for a current code.
        if (string.Equals(target.UserId, currentUser.UserId, StringComparison.Ordinal))
            return UserAccountResult.Of(UserAccountOutcome.ProtectedAccount, target.Email);

        if (await accounts.IsInRoleAsync(target.UserId, AppRoles.Admin, ct))
            return UserAccountResult.Of(UserAccountOutcome.AdminAccount, target.Email);

        IdentityUserSummary? user;
        try
        {
            user = await accounts.ResetTwoFactorAsync(target.UserId, ct);
        }
        catch (IdentityChangePartlySavedException partly)
        {
            // Part of the reset is in effect: it is audited and the sessions end; the admin sees a failure and retries,
            // which finishes the reset.
            await EndSessionsAndAuditAsync(partly.User, $"Admin reset 2FA for {partly.User.Email} (partly saved: {partly.SavedSteps})");
            return UserAccountResult.Of(UserAccountOutcome.NotSaved, partly.User.Email);
        }
        catch (IdentityChangeRefusedException)
        {
            // Not saved: no session cutoff and no audit row claiming a reset.
            return UserAccountResult.Of(UserAccountOutcome.NotSaved, target.Email);
        }
        if (user is null)
            return UserAccountResult.Of(UserAccountOutcome.NothingToChange);

        await EndSessionsAndAuditAsync(user, $"Admin reset 2FA for {user.Email}");
        return UserAccountResult.Of(UserAccountOutcome.Done, user.Email);
    }

    /// <summary>Saved: runs even if the admin's request is cancelled now.</summary>
    private async Task EndSessionsAndAuditAsync(IdentityUserSummary user, string details)
    {
        sessions.EndSessionsStartedBefore(user.UserId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere);
        await liveSessions.EndLiveSessionsAsync(user.UserId, CancellationToken.None);
        await activityLogger.LogAsync("ResetTwoFactor", "User", user.UserId, details, CancellationToken.None);
    }
}

// ═══════════ Lock / unlock ═══════════
