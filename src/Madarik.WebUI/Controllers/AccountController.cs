// Sign-in (password + 2FA + recovery codes) and sign-out. Registration is in RegistrationController and password recovery in PasswordResetController.
using System.Globalization;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class AccountController(
    IActivityLogger activityLogger,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    ISignInAttemptCounter attempts,
    AccountSessionEnder sessionEnder,
    KnownDeviceCookie knownDevices,
    IEmailKeyHasher emailKeys,
    SignInHumanCheck humanCheck) : AccountControllerBase
{
    /// <summary>ViewData flag: the sign-in form shows the human-check widget (the resend form on the page always does).</summary>
    public const string ShowHumanCheckKey = "HumanCheck.ShowOnSignIn";

    [HttpGet("/account/login")]
    [ShowsHumanCheck]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToDashboardByRole();

        // ActiveSessionTrackingMiddleware ended the session: say why (a role change is not a lock). Only the one-time
        // TempData value it wrote counts, never the address. This page is not output-cached, so reading it is safe.
        if (SessionEndedMessage(ActiveSessionTrackingMiddleware.ReasonFromText(
                TempData[ActiveSessionTrackingMiddleware.EndedReasonKey] as string)) is { } message)
            Refuse(message, ToastKind.Warning);

        return View(new LoginViewModel { ReturnUrl = GetSafeReturnUrl(returnUrl) });
    }

    private string? SessionEndedMessage(SessionEndReason? reason) => reason switch
    {
        SessionEndReason.Locked => Text("Ctl_SiteAccount_YourSessionWasTerminatedBecauseYour"),
        SessionEndReason.Deleted => Text("Ctl_SiteAccount_SessionEndedAccountDeleted"),
        SessionEndReason.RolesChanged => Text("Ctl_SiteAccount_SessionEndedRolesChanged"),
        SessionEndReason.SignedOutEverywhere => Text("Ctl_SiteAccount_SessionEndedEverywhere"),
        _ => null
    };

    [HttpPost("/account/login")]
    [UniformResponseTime]
    [RequireHumanCheck(HumanCheckActions.SignIn, Optional = true)]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        model.ReturnUrl = GetSafeReturnUrl(model.ReturnUrl);

        if (!ModelState.IsValid)
        {
            Notify(Text("Toast_FixFields"), ToastKind.Error);
            return View(model);
        }

        // One spelling per address: full-width letters and invisible characters fold away, so another spelling of an email
        // is counted under the same key. A spelling the database still matches to an account (its collation is looser)
        // but that is not the account's own address is treated as an unknown email: it never reaches the account.
        var normalizedEmail = EmailSpelling.Canonical(model.Email);
        var user = await userManager.FindByEmailAsync(normalizedEmail);
        if (user is not null && !string.Equals(user.NormalizedEmail, userManager.NormalizeEmail(normalizedEmail), StringComparison.Ordinal))
            user = null;

        // A browser that signed in to this account before counts on its own counter, so a stranger who keeps the address
        // paused does not keep its owner out. Only a registered account can have one, and a stranger's browser never
        // does, so the answers a stranger sees are the same for every address.
        var deviceId = user is null ? null : knownDevices.DeviceFor(HttpContext, user);
        var counterKey = deviceId is null ? SignInAttemptKeys.Email(normalizedEmail) : SignInAttemptKeys.KnownDevice(deviceId);
        var network = SecuritySanitizer.GetRateLimitPartition(HttpContext);

        if (await HumanCheckRefusalAsync(model, counterKey, network, ct) is { } refused)
            return refused;

        // Every attempt takes a seat before any password is tested, in one atomic step: a burst of parallel posts cannot
        // all read "not paused" and get their passwords tested. A paused email (registered or not) is told how long is
        // left, with the same hashing cost and no password check. The counter decides alone: asking Identity as well
        // would let a registered email through where an unknown one is paused, which tells the two apart.
        var seat = await attempts.TryReserveAsync(counterKey, ct);
        if (!seat.Granted)
        {
            SpendPasswordCheckTime(model.Password);
            if (deviceId is not null)
                knownDevices.Forget(HttpContext, user!.Id); // this browser's own counter paused: it is no longer trusted
            await CountFailedSignInAsync(seat.State, network, ct);
            return SignInPaused(model, seat.State?.LockedFor ?? ISignInAttemptCounter.Lockout);
        }

        if (user is null)
            return await UnknownEmailAsync(model, normalizedEmail, seat, network, ct);

        // The counter limits wrong passwords. Identity's own lockout counts them too only when the counter could not be
        // reached: otherwise anyone could lock any account through Identity (5 wrong posts from anywhere), and the owner's
        // known browser would be refused with it. Identity still refuses an account it holds locked (an administrator's
        // lock, or one from wrong second-factor codes) before the password is checked.
        var wasLocked = await userManager.IsLockedOutAsync(user);
        var result = await signInManager.PasswordSignInAsync(user, model.Password ?? string.Empty, model.RememberMe, lockoutOnFailure: seat.State is null);
        var email = user.Email ?? normalizedEmail;

        if (result.Succeeded)
        {
            await attempts.ResetAsync(counterKey, ct);
            knownDevices.Remember(HttpContext, user);
            return await SignedInWithPasswordAsync(user, email, model.ReturnUrl, ct);
        }

        // Identity rejects an unconfirmed email before it checks the password: without this check any password would reveal that the email is registered.
        if (result.IsNotAllowed && !await userManager.IsEmailConfirmedAsync(user))
            return await UnconfirmedAccountAsync(user, email, model, seat, network, ct);

        // Support for the two-factor flow (2FA / TOTP)
        // The password was right: its seat goes back. Wrong app or recovery codes count on the account's own counter.
        if (result.RequiresTwoFactor)
        {
            await attempts.ReleaseReservationAsync(counterKey, ct);
            return RedirectToAction(nameof(LoginWith2fa), new
            {
                returnUrl = model.ReturnUrl,
                rememberMe = model.RememberMe
            });
        }

        if (result.IsLockedOut)
        {
            // An account that was already locked returns without hashing, so it would be faster than a wrong password and
            // be recognized by timing: we spend the same cost. The attempt that locks it has just checked the real hash,
            // so a second one would make it the slow one.
            if (wasLocked)
                SpendPasswordCheckTime(model.Password);
            else
                await activityLogger.LogAsync("AccountLockoutTriggered", nameof(ApplicationUser), user.Id, "Account locked out due to repeated failed login attempts (Brute-Force Defense).", ct, actorUserId: user.Id, actorEmail: email);
            // The page shows only the counter for this address, exactly what an unknown email would get: Identity's own
            // lock (an administrator's, or one from wrong codes) never shows, so it cannot reveal that the email exists.
            return await WrongAttemptAsync(seat, model, network, ct);
        }

        await LogSecurityEventAsync(user.Id, email, "Login.Failed",
            deviceId is null ? "Wrong password" : "Wrong password from a known browser", ct);
        return await WrongAttemptAsync(seat, model, network, ct);
    }

    /// <summary>
    /// After failed attempts (the address's counter, or the caller's network) the post needs a passed human check,
    /// decided from the counters alone, which count registered and unknown addresses alike. A post without one is
    /// answered before any seat is taken or password tested, at the same hashing cost, so it neither spends an attempt
    /// nor tells anything about the address. Null when the post may go on; a passed check skips nothing after it.
    /// </summary>
    private async Task<ViewResult?> HumanCheckRefusalAsync(LoginViewModel model, SignInAttemptKey counterKey, string network, CancellationToken ct)
    {
        if (!await humanCheck.IsRequiredAsync(counterKey, network, ct))
            return null;

        var outcome = await humanCheck.CheckAsync(HttpContext, ct);
        if (outcome == HumanCheckOutcome.Passed)
            return null;

        SpendPasswordCheckTime(model.Password);
        RefuseInForm(RequireHumanCheckAttribute.MessageFor(HttpContext, outcome));
        ViewData[ShowHumanCheckKey] = true;
        return View(model);
    }

    /// <summary>
    /// Says how many attempts are left after this seat, or how long the pause lasts after the last one. An unknown email
    /// is counted and paused the same way, so the answers never tell a registered email from an unknown one.
    /// </summary>
    private async Task<ViewResult> WrongAttemptAsync(SignInReservation seat, LoginViewModel model, string network, CancellationToken ct)
    {
        await CountFailedSignInAsync(seat.State, network, ct);
        var after = seat.State ?? new SignInAttempts(0, null);
        if (after.IsLocked)
            return SignInPaused(model, after.LockedFor!.Value);

        RefuseInForm(Counted("Ctl_SiteAccount_WrongSignInLeft", after.Remaining));
        return View(model);
    }

    /// <summary>
    /// Counts the failure for the caller's network and, when the next post will need the human check, shows the widget
    /// already, so the visitor is not refused once more for a check they never saw.
    /// </summary>
    private async Task CountFailedSignInAsync(SignInAttempts? after, string network, CancellationToken ct)
    {
        if (await humanCheck.RecordFailureAsync(after, network, ct))
            ViewData[ShowHumanCheckKey] = true;
    }

    /// <summary>A counted sentence (keys prefix One/Two/Few/Many) in the page language, with the number filled in.</summary>
    private string Counted(string prefix, int count)
        => new CountedText(Text(prefix + "One"), Text(prefix + "Two"), Text(prefix + "Few"), Text(prefix + "Many")).For(count);

    private ViewResult SignInPaused(LoginViewModel model, TimeSpan left)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        RefuseInForm(Counted("Ctl_SiteAccount_SignInPaused", minutes));
        return View(model);
    }

    private async Task<IActionResult> UnknownEmailAsync(LoginViewModel model, string typedEmail, SignInReservation seat, string network, CancellationToken ct)
    {
        // The same cost as verifying a real password: without it an unregistered email returns faster, and timing reveals which emails are registered.
        SpendPasswordCheckTime(model.Password);

        // The email as typed may be a password the owner typed in the wrong field: only a keyed hash of it is logged, which
        // still lets an administrator see repeated attempts at one address and says nothing without the server's secret.
        await LogSecurityEventAsync("anonymous", TypedIdentifierKey(typedEmail), "Login.UnknownEmail", "Sign-in attempt with an unregistered email", ct);

        // Counted like a wrong password on a real account (no user enumeration)
        return await WrongAttemptAsync(seat, model, network, ct);
    }

    private async Task<IActionResult> SignedInWithPasswordAsync(ApplicationUser user, string email, string? returnUrl, CancellationToken ct)
    {
        await RememberLanguageIfUnsetAsync(user);
        var roles = await userManager.GetRolesAsync(user);
        var userAgent = Request.Headers.UserAgent.ToString();
        await LogSecurityEventAsync(user.Id, email, "Login.Success",
            $"Signed in ({string.Join(", ", roles)}) · {userAgent[..Math.Min(120, userAgent.Length)]}", ct);
        Notify(Text("Toast_SignedIn"));
        return RedirectAfterSignIn(returnUrl);
    }

    /// <summary>
    /// Identity refuses an unconfirmed email before it checks the password. The answer is the general wrong-attempt reply,
    /// right password or wrong, after the same hashing cost: anyone can sign up with an address they do not own and so
    /// set its password, and a "not confirmed" answer to that password told them the address had no confirmed account.
    /// The seat stays counted either way. The page always offers to resend the activation link, and "forgot password"
    /// sends it to an unconfirmed address.
    /// </summary>
    private async Task<IActionResult> UnconfirmedAccountAsync(ApplicationUser user, string email, LoginViewModel model, SignInReservation seat, string network, CancellationToken ct)
    {
        SpendPasswordCheckTime(model.Password);
        await LogSecurityEventAsync(user.Id, email, "Login.Unconfirmed", "Sign-in attempt on an unconfirmed account", ct);
        return await WrongAttemptAsync(seat, model, network, ct);
    }

    /// <summary>The cost of hashing a real password, so a refusal without one is not told apart by its timing.</summary>
    private void SpendPasswordCheckTime(string? password)
        => userManager.PasswordHasher.VerifyHashedPassword(TimingDummyUser, TimingDummyHash, password ?? string.Empty);

    private IActionResult RedirectAfterSignIn(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(LocalUrl.Encode(returnUrl));

        return RedirectToDashboardByRole();
    }

    /// <summary>An account created before the email language was saved: we save the language of the page they signed in from (the language button changes it later).</summary>
    private async Task RememberLanguageIfUnsetAsync(ApplicationUser user)
    {
        if (!string.IsNullOrEmpty(user.PreferredLanguage))
            return;
        user.PreferredLanguage = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "ar" : "en";
        _ = await userManager.UpdateAsync(user); // best effort: only the email language
    }

    [HttpGet("/account/login-2fa")]
    public async Task<IActionResult> LoginWith2fa(bool rememberMe, string? returnUrl = null)
    {
        var user = await signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
            return RedirectToAction(nameof(Login));

        return await TwoFactorFormAsync(user, GetSafeReturnUrl(returnUrl), rememberMe);
    }

    private async Task<ViewResult> TwoFactorFormAsync(ApplicationUser user, string? safeReturnUrl, bool rememberMe)
    {
        ViewData["ReturnUrl"] = safeReturnUrl;
        ViewData["RememberMe"] = rememberMe;
        ViewData["OfferRememberDevice"] = !await IsStaffAsync(user);
        return View(nameof(LoginWith2fa));
    }

    /// <summary>
    /// Admins and instructors are never offered "trust this browser": a remembered browser skips the second factor at
    /// every later sign-in, which the staff 2FA rule exists to prevent.
    /// </summary>
    private async Task<bool> IsStaffAsync(ApplicationUser user)
        => await userManager.IsInRoleAsync(user, AppRoles.Admin) || await userManager.IsInRoleAsync(user, AppRoles.Instructor);

    [HttpPost("/account/login-2fa")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoginWith2fa(
        string twoFactorCode,
        bool rememberMe,
        bool rememberMachine = false,
        string? returnUrl = null,
        CancellationToken ct = default)
    {
        var safeReturnUrl = GetSafeReturnUrl(returnUrl);

        var user = await signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
            return RedirectToAction(nameof(Login));

        // A seat of the account's own counter before the code is checked, in one atomic step: Identity's lockout loses
        // increments under parallel posts, and a per-address or per-network count would give an attacker who already has
        // the password a fresh set of guesses from every network.
        var counterKey = SignInAttemptKeys.SecondFactor(user.Id);
        if (!(await attempts.TryReserveAsync(counterKey, ct)).Granted)
        {
            Refuse(Text("Ctl_SiteAccount_AccountLockedDueToInvalid2FA"));
            return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
        }

        var result = await signInManager.TwoFactorAuthenticatorSignInAsync(
            TwoFactorService.NormalizeAppCode(twoFactorCode),
            rememberMe,
            rememberMachine && !await IsStaffAsync(user));

        if (result.Succeeded)
        {
            await attempts.ResetAsync(counterKey, ct);
            knownDevices.Remember(HttpContext, user);
            await RememberLanguageIfUnsetAsync(user);
            await activityLogger.LogAsync("TwoFactorLoginVerified", nameof(ApplicationUser), user.Id, "Authenticated via TOTP 2FA verification.", ct, actorUserId: user.Id, actorEmail: user.Email ?? "user");
            Notify(Text("Toast_SignedIn"));
            return RedirectAfterSignIn(safeReturnUrl);
        }

        Refuse(Text(result.IsLockedOut ? "Ctl_SiteAccount_AccountLockedDueToInvalid2FA" : "Ctl_SiteAccount_InvalidAuthenticatorCode"));
        return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
    }

    [HttpPost("/account/logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var uid = userManager.GetUserId(User);
        if (uid is not null)
        {
            await LogSecurityEventAsync(uid, User.Identity?.Name ?? uid, "Logout", "Signed out", ct);

            // Rotate the SecurityStamp: a copied or stolen cookie becomes invalid instead of staying valid until the 8 hours end.
            var user = await userManager.FindByIdAsync(uid);
            // A refused rotation is logged: the copied cookie stays valid until it expires, so the admin knows that sign-out did not invalidate it.
            if (user is not null && !(await userManager.UpdateSecurityStampAsync(user)).Succeeded)
                await LogSecurityEventAsync(uid, User.Identity?.Name ?? uid, "Logout.StampNotRotated", "Signed out, but the security stamp was not rotated", ct);

            // The stamp is checked only every few minutes and never on an open WebSocket: a cutoff ends every session of
            // this account now on every server (the stamp already signs them all out), and their hub connections end too.
            await sessionEnder.EndAllAsync(uid);
        }

        await signInManager.SignOutAsync();
        Notify(Text("Toast_SignedOut"), ToastKind.Info);
        return RedirectToAction("Index", "Home", new { area = "" });
    }

    [HttpPost("/account/login-recovery")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoginWithRecoveryCode(
        string recoveryCode,
        bool rememberMe,
        string? returnUrl = null,
        CancellationToken ct = default)
    {
        var safeReturnUrl = GetSafeReturnUrl(returnUrl);

        var user = await signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
            return RedirectToAction(nameof(Login));

        // TwoFactorRecoveryCodeSignInAsync neither counts wrong attempts nor checks the lockout: an account locked by wrong app codes
        // would still have a second guessing door. Both channels use the same lockout counter.
        if (await userManager.IsLockedOutAsync(user))
        {
            Refuse(Text("Ctl_SiteAccount_AccountLockedDueToInvalid2FA"));
            return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
        }

        // Typed in any case, with or without the dash. Something that cannot be a recovery code (empty, the wrong length)
        // never reaches Identity, which matches an empty code against an account with no codes stored. It is not counted
        // either: it could never match.
        var cleanRecoveryCode = TwoFactorService.NormalizeRecoveryCode(recoveryCode);
        if (cleanRecoveryCode.Length == 0)
        {
            Refuse(Text("Ctl_SiteAccount_InvalidOrAlreadyUsedBackupRecovery"));
            return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
        }

        // The same per-account counter as app codes: both doors to the second factor share one limit.
        var counterKey = SignInAttemptKeys.SecondFactor(user.Id);
        if (!(await attempts.TryReserveAsync(counterKey, ct)).Granted)
        {
            Refuse(Text("Ctl_SiteAccount_AccountLockedDueToInvalid2FA"));
            return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
        }

        var result = await signInManager.TwoFactorRecoveryCodeSignInAsync(cleanRecoveryCode);

        if (result.Succeeded)
        {
            await attempts.ResetAsync(counterKey, ct);
            knownDevices.Remember(HttpContext, user);
            await activityLogger.LogAsync("TwoFactorRecoveryCodeUsed", nameof(ApplicationUser), user.Id, "Emergency 2FA backup recovery code used to sign in.", ct, actorUserId: user.Id, actorEmail: user.Email ?? "user");
            Notify(Text("Toast_SignedIn"));
            return RedirectAfterSignIn(safeReturnUrl);
        }

        _ = await userManager.AccessFailedAsync(user); // a second lock; the seat above is what limits, and the code is refused either way
        Refuse(await userManager.IsLockedOutAsync(user)
            ? Text("Ctl_SiteAccount_AccountLockedDueToInvalid2FA")
            : Text("Ctl_SiteAccount_InvalidOrAlreadyUsedBackupRecovery"));
        return await TwoFactorFormAsync(user, safeReturnUrl, rememberMe);
    }

    // ═══════════════════════ Email confirmation ═══════════════════════

    // ═══════════════════════ Helpers ═══════════════════════

    /// <summary>All sign-in/sign-out/registration events appear on the admin activity log page.</summary>
    private static readonly ApplicationUser TimingDummyUser = new() { UserName = "timing-dummy" };
    private static readonly string TimingDummyHash =
        new PasswordHasher<ApplicationUser>().HashPassword(TimingDummyUser, Guid.NewGuid().ToString("N"));

    /// <summary>
    /// What the activity log keeps of an address typed at sign-in that matches no account: the first 16 hex digits of its
    /// keyed hash, never any of its text. A password typed into the email field (with one "@", it passes as an address)
    /// is therefore not readable in the log, its exports or its backups.
    /// </summary>
    private string TypedIdentifierKey(string typed) => "key:" + emailKeys.Hash(typed)[..16];

    private async Task LogSecurityEventAsync(string userId, string email, string action, string details, CancellationToken ct)
    {
        await activityLogger.LogAsync(action, nameof(ApplicationUser), userId, details, ct, actorUserId: userId, actorEmail: email);
    }
}
