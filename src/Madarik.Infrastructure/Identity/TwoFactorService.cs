using System.Security.Claims;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

/// <summary>How a two-factor change on the security page ended.</summary>
public enum TwoFactorOutcome
{
    Done,

    /// <summary>Already in the state asked for (on when enabling or setting up): nothing to do.</summary>
    AlreadyInThatState,

    WrongPassword,
    LockedOut,

    /// <summary>No key from a setup step in the last <see cref="AuthenticatorKeys.PendingLifetime"/>.</summary>
    NoPendingSetup,

    InvalidCode,

    /// <summary>Identity refused a save (the account changed meanwhile).</summary>
    NotSaved
}

/// <param name="Key">The new authenticator key (base32), only when <see cref="Outcome"/> is Done.</param>
public sealed record TwoFactorSetupResult(TwoFactorOutcome Outcome, string? Key = null);

/// <param name="RecoveryCodes">The new recovery codes, shown once; empty unless <see cref="Outcome"/> is Done.</param>
public sealed record TwoFactorCodesResult(TwoFactorOutcome Outcome, string[] RecoveryCodes)
{
    public static TwoFactorCodesResult Refused(TwoFactorOutcome outcome) => new(outcome, []);
}

/// <summary>
/// Turning the authenticator app (TOTP) on and off for the signed-in user, and the password and code checks that guard
/// it and the other security pages. Every check takes a seat of the account's own security-check counter
/// (<see cref="SignInAttemptKeys.SecurityCheck"/>) before anything is verified, in one atomic step, and a right answer
/// gives it back: a burst of parallel posts gets no more guesses than the counter allows (Identity's lockout, which still
/// counts as a second lock, loses increments under concurrency). The counter is separate from the sign-in counter, so a
/// visitor who pauses the address at sign-in cannot block the owner here. When the counter's store is down a seat is
/// granted and Identity's lockout is the only limit.
/// The HTTP context is passed in per call (never stored): the cookie refresh and the "keep this device" session rule
/// need the current request.
/// </summary>
public sealed class TwoFactorService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IActivityLogger activityLogger,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    TwoFactorStatusCache twoFactorStatus,
    TimeProvider clock,
    ISignInAttemptCounter attempts)
{
    public const int RecoveryCodeCount = 10;

    public Task<bool> HasPendingSetupAsync(ApplicationUser user) => AuthenticatorKeys.HasPendingAsync(userManager, user, clock.GetUtcNow());

    public async Task<int> CountRecoveryCodesAsync(ApplicationUser user)
        => user.TwoFactorEnabled ? await userManager.CountRecoveryCodesAsync(user) : 0;

    /// <summary>
    /// Step one of turning 2FA on: the current password (wrong ones count toward the lockout), then a new pending key.
    /// Someone who finds an open session cannot read a key without the password.
    /// </summary>
    public async Task<TwoFactorSetupResult> StartSetupAsync(ApplicationUser user, string? currentPassword, CancellationToken ct)
    {
        if (user.TwoFactorEnabled)
            return new(TwoFactorOutcome.AlreadyInThatState);

        var check = await CheckCurrentPasswordAsync(user, currentPassword, ct);
        if (check != TwoFactorOutcome.Done)
            return new(check);

        var key = await AuthenticatorKeys.CreatePendingAsync(userManager, user, clock.GetUtcNow());
        await activityLogger.LogAsync("TwoFactor.SetupStarted", nameof(ApplicationUser), user.Id, "New authenticator key created after a password check", ct);
        return new(TwoFactorOutcome.Done, key);
    }

    /// <summary>
    /// Confirms the pending key with a code from the app. Every other session of the user ends (turning
    /// 2FA on signs out the other devices); this device stays and its new cookie carries the new stamp and 2FA state.
    /// </summary>
    public async Task<TwoFactorCodesResult> EnableAsync(HttpContext http, ApplicationUser user, string? code, CancellationToken ct = default)
    {
        if (user.TwoFactorEnabled)
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.AlreadyInThatState);

        if (await userManager.IsLockedOutAsync(user))
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.LockedOut);

        // Only a key created by the setup step (after the password check) in the last 15 minutes can be confirmed.
        if (!await HasPendingSetupAsync(user))
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.NoPendingSetup);

        var checkedCode = await CheckCodeAsync(user, () => VerifyAuthenticatorCodeAsync(user, code), ct);
        if (checkedCode != TwoFactorOutcome.Done)
            return TwoFactorCodesResult.Refused(checkedCode);

        // The recovery codes are saved before 2FA is turned on: an account with 2FA on and no stored codes must never
        // exist (Identity would match an empty recovery code against an empty list). Not saved: 2FA stays off.
        if (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount) is not { } generated)
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.NotSaved);
        var codes = generated.ToArray();

        // Rotates the security stamp. Refused (the account changed meanwhile): nothing is turned on and no session ends;
        // the codes just saved stay unused, and the next setup replaces them.
        if (!(await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.NotSaved);
        twoFactorStatus.Forget(user.Id);

        EndOtherSessionsKeepingThisOne(http, user.Id);
        await signInManager.RefreshSignInAsync(user);
        await activityLogger.LogAsync("TwoFactor.Enabled", nameof(ApplicationUser), user.Id, "Authenticator app (TOTP) enabled; other sessions ended", CancellationToken.None);
        return new(TwoFactorOutcome.Done, codes);
    }

    public async Task<TwoFactorCodesResult> RegenerateRecoveryCodesAsync(ApplicationUser user, string? code, CancellationToken ct)
    {
        if (await userManager.IsLockedOutAsync(user))
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.LockedOut);

        if (!user.TwoFactorEnabled)
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.InvalidCode);

        var checkedCode = await CheckCodeAsync(user, () => VerifyAuthenticatorCodeAsync(user, code), ct);
        if (checkedCode != TwoFactorOutcome.Done)
            return TwoFactorCodesResult.Refused(checkedCode);

        // null = Identity did not save the new codes: the old ones still work, so nothing is shown or logged as revoked.
        if (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount) is not { } generated)
            return TwoFactorCodesResult.Refused(TwoFactorOutcome.NotSaved);

        await activityLogger.LogAsync("TwoFactor.RecoveryCodesRegenerated", nameof(ApplicationUser), user.Id, "New recovery codes generated (old ones revoked)", ct);
        return new(TwoFactorOutcome.Done, generated.ToArray());
    }

    /// <summary>
    /// Turning 2FA off needs a current code from the app or a recovery code, so whoever took over an open session cannot
    /// do it. NotSaved after the switch itself was saved means only removing the key was refused: 2FA is off anyway.
    /// </summary>
    public async Task<TwoFactorOutcome> DisableAsync(HttpContext http, ApplicationUser user, string? code, CancellationToken ct = default)
    {
        // Already off: nothing to verify. Redeeming a recovery code here would match an empty code against an account
        // with no codes stored, and a "right" answer resets Identity's count of wrong ones.
        if (!user.TwoFactorEnabled)
            return TwoFactorOutcome.AlreadyInThatState;

        if (await userManager.IsLockedOutAsync(user))
            return TwoFactorOutcome.LockedOut;

        var checkedCode = await CheckCodeAsync(user, async () =>
            await VerifyAuthenticatorCodeAsync(user, code) || await RedeemRecoveryCodeAsync(user, code), ct);
        if (checkedCode != TwoFactorOutcome.Done)
            return checkedCode;

        // Refused (the account changed meanwhile): 2FA stays on, the key stays, nothing is audited as turned off.
        if (!(await userManager.SetTwoFactorEnabledAsync(user, false)).Succeeded)
            return TwoFactorOutcome.NotSaved;
        twoFactorStatus.Forget(user.Id);

        // Saved: everything below runs even if the request is cancelled now.
        // A staff member's other sessions end at once (they may have passed the staff 2FA rule with a code; the rotated
        // stamp alone would leave them up to 2 minutes). This device stays like on "enable". Open hub connections keep
        // the claims they were opened with, so they are all ended, this tab's included (the cutoff never keeps a hub
        // connection): they reconnect and are refused while staff 2FA is required. A student's sessions and tabs are
        // left alone (the reload would lose what they are typing for nothing).
        if (http.User.IsInRole(AppRoles.Admin) || http.User.IsInRole(AppRoles.Instructor))
        {
            EndOtherSessionsKeepingThisOne(http, user.Id);
            await liveSessions.EndLiveSessionsAsync(user.Id, CancellationToken.None);
        }

        // 2FA is off whatever happens next: a refused key removal must not skip the cookie refresh or the audit row.
        var keyRemoved = await TryRemoveKeyAsync(user);
        await RefreshSignInWithoutSecondFactorAsync(http, user);
        await activityLogger.LogAsync("TwoFactor.Disabled", nameof(ApplicationUser), user.Id,
            keyRemoved ? "Authenticator app (TOTP) disabled and key removed" : "Authenticator app (TOTP) disabled; removing the key was refused",
            CancellationToken.None);

        return keyRemoved ? TwoFactorOutcome.Done : TwoFactorOutcome.NotSaved;
    }

    /// <summary>
    /// A current code from the app, for actions that re-confirm the person (deleting the account). It takes a seat of the
    /// security-check counter like every check here; a wrong code also counts toward Identity's lockout, a right one
    /// leaves that count as it is.
    /// </summary>
    public async Task<bool> ConfirmWithAuthenticatorCodeAsync(ApplicationUser user, string? code, CancellationToken ct = default)
    {
        var key = SignInAttemptKeys.SecurityCheck(user.Id);
        if (!(await attempts.TryReserveAsync(key, ct)).Granted)
            return false;

        if (await VerifyAuthenticatorCodeAsync(user, code))
        {
            await attempts.ReleaseReservationAsync(key, ct);
            return true;
        }
        _ = await userManager.AccessFailedAsync(user); // a second lock; the seat above is what limits, and the code is refused either way
        return false;
    }

    /// <summary>
    /// The signed-in user's current password, for the security pages (2FA setup, password and email change, account
    /// deletion): a seat of the security-check counter first, then Identity's check with its lockout. A right password
    /// gives the seat back.
    /// </summary>
    public async Task<TwoFactorOutcome> CheckCurrentPasswordAsync(ApplicationUser user, string? currentPassword, CancellationToken ct = default)
    {
        var key = SignInAttemptKeys.SecurityCheck(user.Id);
        if (!(await attempts.TryReserveAsync(key, ct)).Granted)
            return TwoFactorOutcome.LockedOut;

        var check = await signInManager.CheckPasswordSignInAsync(user, currentPassword ?? string.Empty, lockoutOnFailure: true);
        if (!check.Succeeded)
            return check.IsLockedOut ? TwoFactorOutcome.LockedOut : TwoFactorOutcome.WrongPassword;

        await attempts.ReleaseReservationAsync(key, ct);
        return TwoFactorOutcome.Done;
    }

    /// <summary>
    /// The other sessions of the user end now; this device stays: the cutoff keeps the session it is in until its new
    /// cookie arrives, and the new cookie starts a fresh session after the cutoff. A cookie from before session start
    /// times has none to keep by: it is kept as a legacy session, or a request of this page racing the response would
    /// sign the user out and delete the new cookie.
    /// </summary>
    private void EndOtherSessionsKeepingThisOne(HttpContext http, string userId)
    {
        sessions.EndSessionsStartedBefore(userId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere,
            keepSessionStartedAt: SessionStartClaim.Read(http.User) ?? SessionCutoff.LegacySessionStart);
        SessionStartOnSignIn.StartNewSession(http);
    }

    private async Task<bool> TryRemoveKeyAsync(ApplicationUser user)
    {
        try
        {
            await AuthenticatorKeys.RemoveAsync(userManager, user);
            // The recovery codes go with the key: they would come back to life if 2FA were turned on without new ones.
            IdentityResults.Check(await userManager.RemoveAuthenticationTokenAsync(user, AuthenticatorKeys.LoginProvider, RecoveryCodesTokenName));
            return true;
        }
        catch (IdentityChangeRefusedException)
        {
            return false;
        }
    }

    /// <summary>
    /// RefreshSignInAsync copies "amr" to the new cookie, so a staff member who signed in with a code and then turned
    /// 2FA off kept amr=mfa and passed the staff 2FA rule. Same refresh, without that claim.
    /// </summary>
    private async Task RefreshSignInWithoutSecondFactorAsync(HttpContext http, ApplicationUser user)
    {
        var auth = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (auth.Principal?.Identity?.IsAuthenticated != true ||
            !string.Equals(userManager.GetUserId(auth.Principal), user.Id, StringComparison.Ordinal))
            return;

        var claims = auth.Principal.FindAll(ClaimTypes.AuthenticationMethod).ToList();
        await signInManager.SignInWithClaimsAsync(user, auth.Properties, claims);
    }

    /// <summary>
    /// One code check: a seat of the security-check counter before the code is verified (refused while paused), then
    /// Identity's count as a second lock. A right code gives the seat back. Identity's results are not what limits (the
    /// seat is), so a refused count never turns a right code into a wrong one or the other way round.
    /// </summary>
    private async Task<TwoFactorOutcome> CheckCodeAsync(ApplicationUser user, Func<Task<bool>> verify, CancellationToken ct)
    {
        var key = SignInAttemptKeys.SecurityCheck(user.Id);
        if (!(await attempts.TryReserveAsync(key, ct)).Granted)
            return TwoFactorOutcome.LockedOut;

        if (!await verify())
        {
            _ = await userManager.AccessFailedAsync(user); // a second lock; the code is refused either way
            return TwoFactorOutcome.InvalidCode;
        }

        _ = await userManager.ResetAccessFailedCountAsync(user); // the code was right either way
        await attempts.ReleaseReservationAsync(key, ct);
        return TwoFactorOutcome.Done;
    }

    /// <summary>
    /// A recovery code in its one stored form; anything that cannot be one (empty, the wrong length) is refused before
    /// Identity sees it, since Identity matches an empty code against an account that has no codes stored.
    /// </summary>
    private async Task<bool> RedeemRecoveryCodeAsync(ApplicationUser user, string? code)
    {
        var recoveryCode = NormalizeRecoveryCode(code);
        return recoveryCode.Length > 0 && (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, recoveryCode)).Succeeded;
    }

    private async Task<bool> VerifyAuthenticatorCodeAsync(ApplicationUser user, string? code)
        => await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, NormalizeAppCode(code));

    /// <summary>Spaces and dashes people type between the digit groups of an app code.</summary>
    public static string NormalizeAppCode(string? code)
        => (code ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty).Trim();

    /// <summary>Identity's token name for the recovery codes (UserManager has no call that removes them).</summary>
    private const string RecoveryCodesTokenName = "RecoveryCodes";

    /// <summary>
    /// A recovery code as Identity stores it, XXXXX-XXXXX in upper case, however it was typed (lower case, spaces,
    /// without the dash). Empty when the input cannot be a recovery code: callers refuse it without asking Identity.
    /// </summary>
    public static string NormalizeRecoveryCode(string? code)
    {
        var compact = new string((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return compact.Length == 10 ? compact[..5] + "-" + compact[5..] : string.Empty;
    }
}
