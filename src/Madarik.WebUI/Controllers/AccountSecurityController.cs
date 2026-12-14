// The security page for all users (student, instructor, admin): two-factor authentication through an Authenticator app (TOTP).
// Two-factor authentication used to live only in /student/profile, so an instructor without the student role could not enable it,
// there was no QR code, and turning it off needed no verification. The rules for enabling, disabling and ending sessions are in TwoFactorService.
using Madarik.Application.Features.Account;
using Madarik.Infrastructure.Identity;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

/// <param name="HasPendingSetup">2FA is off and a key was created by a setup step: the code form is shown.</param>
/// <param name="SharedKey">Only in the response to the setup step (after the password check), never on a plain GET.</param>
public sealed record AccountSecurityViewModel(
    string Email,
    bool IsTwoFactorEnabled,
    bool HasPendingSetup,
    int RecoveryCodesLeft,
    bool IsRequired,
    string? SharedKey = null,
    string? QrCodeDataUri = null,
    string[]? NewRecoveryCodes = null);

public sealed record ConfirmEmailChangeViewModel(string UserId, string NewEmail, string Code);

[Authorize]
[NoResponseCompression] // shows the authenticator key and recovery codes
public sealed class AccountSecurityController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    TwoFactorService twoFactor,
    Mediator.ISender sender,
    EmailLinkBaseUrl linkBase,
    AccountSessionEnder sessionEnder) : MadarikControllerBase
{
    /// <summary>Reads only: opening the page never creates a key or changes the security stamp.</summary>
    [HttpGet("/account/security")]
    public async Task<IActionResult> Index(bool required = false)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        return View(await BuildModelAsync(user, required));
    }

    /// <summary>
    /// Step one of turning 2FA on: the current password, then a new key shown only in this response.
    /// </summary>
    [HttpPost("/account/security/setup")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(string currentPassword, bool required = false, CancellationToken ct = default)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        var setup = await twoFactor.StartSetupAsync(user, currentPassword, ct);
        switch (setup.Outcome)
        {
            case TwoFactorOutcome.AlreadyInThatState:
                return RedirectToAction(nameof(Index));
            case TwoFactorOutcome.WrongPassword or TwoFactorOutcome.LockedOut:
                NotifyPasswordRefused(setup.Outcome == TwoFactorOutcome.LockedOut);
                return RedirectToAction(nameof(Index), new { required });
        }

        var key = setup.Key!;
        var model = await BuildModelAsync(user, required) with
        {
            SharedKey = AuthenticatorKeyDisplay.Grouped(key),
            QrCodeDataUri = AuthenticatorKeyDisplay.QrCodeDataUri(AccountName(user), key)
        };
        return View("Index", model);
    }

    [HttpPost("/account/security/enable")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Enable(string code, CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        var enabled = await twoFactor.EnableAsync(HttpContext, user, code, ct);
        if (enabled.Outcome != TwoFactorOutcome.Done)
        {
            return Refused(enabled.Outcome, enabled.Outcome == TwoFactorOutcome.NoPendingSetup
                ? "Ctl_SiteAccountSecurity_StartSetupFirst"
                : "Ctl_SiteAccountSecurity_ThatCodeIsNotValidMake");
        }

        // Recovery codes are shown once, on this page only (not kept in TempData/cookies)
        return await ShowRecoveryCodesAsync(user, enabled.RecoveryCodes, "Ctl_SiteAccountSecurity_TwoFactorAuthenticationIsOn");
    }

    [HttpPost("/account/security/recovery-codes")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateRecoveryCodes(string code, CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        var regenerated = await twoFactor.RegenerateRecoveryCodesAsync(user, code, ct);
        if (regenerated.Outcome != TwoFactorOutcome.Done)
            return Refused(regenerated.Outcome, "Ctl_SiteAccountSecurity_InvalidAuthenticatorCode");

        return await ShowRecoveryCodesAsync(user, regenerated.RecoveryCodes, "Ctl_SiteAccountSecurity_NewRecoveryCodesGeneratedTheOld");
    }

    [HttpPost("/account/security/disable")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable(string code, CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        // Turning it off needs a current app code (or a recovery code) so that someone who stole an open session cannot turn it off
        var outcome = await twoFactor.DisableAsync(HttpContext, user, code, ct);
        if (outcome != TwoFactorOutcome.Done)
            return Refused(outcome, "Ctl_SiteAccountSecurity_EnterAValidAppCodeOr");

        Notify(Text("Ctl_SiteAccountSecurity_TwoFactorAuthenticationTurnedOffAnd"));
        return RedirectToAction(nameof(Index));
    }

    // ───────────── Change password ─────────────

    /// <summary>
    /// For all roles (it used to be in /student/profile only, so instructors and admins could change it only through "forgot password").
    /// The current password is checked first and counts toward the lockout: someone with an open session cannot guess it without limit. After success: an audit entry and an alert email.
    /// </summary>
    [HttpPost("/account/security/password")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        // Checked before the current password, so a mistyped confirmation never counts as a failed sign-in.
        if (!ModelState.IsValid)
        {
            Notify(ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).First(m => !string.IsNullOrWhiteSpace(m)), ToastKind.Error);
            return RedirectToAction(nameof(Index), null, "password");
        }

        var currentPassword = model.CurrentPassword ?? string.Empty;
        if (!await CurrentPasswordAcceptedAsync(user, currentPassword, ct))
            return RedirectToAction(nameof(Index));

        var result = await userManager.ChangePasswordAsync(user, currentPassword, model.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            Notify(string.Join(" ", result.Errors.Select(e => e.Description)), ToastKind.Error);
            return RedirectToAction(nameof(Index));
        }

        // The other devices end now and so do every open hub connection (the rotated stamp never reaches a WebSocket);
        // this device stays, with a fresh session after the cutoff.
        await sessionEnder.EndOthersKeepingThisOneAsync(HttpContext, user.Id);
        await signInManager.RefreshSignInAsync(user);
        await sender.Send(new NotifyPasswordChangedCommand(linkBase.For(Request)), ct);
        Notify(Text("Ctl_StudentProfile_PasswordUpdatedSuccessfully"));
        return RedirectToAction(nameof(Index));
    }

    // ───────────── Change email ─────────────

    /// <summary>
    /// The current password is required (someone who stole an open session cannot move the account to their own email), and wrong attempts count toward the lockout.
    /// The link goes to the new email, and the old one receives an alert.
    /// </summary>
    [HttpPost("/account/security/email")]
    [UniformResponseTime]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestEmailChange(string newEmail, string currentPassword, CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        if (!await CurrentPasswordAcceptedAsync(user, currentPassword, ct))
            return RedirectToAction(nameof(Index));

        var outcome = await sender.Send(new RequestEmailChangeCommand(newEmail ?? string.Empty, linkBase.For(Request)), ct);
        switch (outcome)
        {
            case EmailChangeRequestOutcome.SameAsCurrent:
                Notify(Text("Ctl_SiteAccountSecurity_SameEmail"), ToastKind.Info);
                break;
            case EmailChangeRequestOutcome.TooManyRequests:
                Notify(Text("Ctl_SiteAccountSecurity_EmailChangeTooMany"), ToastKind.Warning);
                break;
            default:
                Notify(Text("Ctl_SiteAccountSecurity_EmailChangeLinkSent"));
                break;
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// The link opens a page with a confirm button and changes nothing by itself: link scanners in mail clients open links automatically.
    /// The page shows the address only once the link is known to be live for it; any other link gets the general
    /// "link not valid" page, so nobody can put text of their own on a page of the site. No rate limit here: mail
    /// scanners open the link too, and checking a code changes nothing.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("/account/email/confirm")]
    public async Task<IActionResult> ConfirmEmailChange(string? userId, string? email, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code))
            return InvalidEmailLink();

        try
        {
            if (!await sender.Send(new IsEmailChangeLinkValidQuery(userId, email, code), ct))
                return InvalidEmailLink();
        }
        catch (Madarik.Application.Common.Exceptions.ValidationException)
        {
            return InvalidEmailLink();   // too long, or not an address: never a live link
        }

        return View("ConfirmEmailChange", new ConfirmEmailChangeViewModel(userId, email, code));
    }

    [AllowAnonymous]
    [HttpPost("/account/email/confirm")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmEmailChangePost(string userId, string email, string code, CancellationToken ct)
    {
        if (!await sender.Send(new ConfirmEmailChangeCommand(userId ?? string.Empty, email ?? string.Empty, code ?? string.Empty, linkBase.For(Request)), ct))
            return InvalidEmailLink();

        // The SecurityStamp changed. Every session of the account ends now on every server, with its hub connections
        // (the stamp alone waited for the next check and never reached an open WebSocket), and this browser signs out.
        await sessionEnder.EndAllAsync(userId!);
        if (User.Identity?.IsAuthenticated == true)
            await signInManager.SignOutAsync();

        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SiteAccountEmail_Changed"),
            Text("Ctl_SiteAccountEmail_ChangedBody"),
            Text("AccountLogin_SignIn2"),
            "/account/login"));
    }

    public const string AccountDeletedFlag = "AccountDeleted";

    /// <summary>After deleting the account (ProfileController.DeleteAccount): a public page because the session has ended.</summary>
    [AllowAnonymous]
    [HttpGet("/account/deleted")]
    public IActionResult AccountDeleted()
    {
        if (TempData[AccountDeletedFlag] is null)
            return Redirect("/");

        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_StudentProfile_AccountDeleted"),
            Text("Ctl_StudentProfile_AccountDeletedBody"),
            Text("Ctl_StudentProfile_BackToHome"),
            "/",
            StatusTone.Info));
    }

    private ViewResult InvalidEmailLink() => View("StatusPage", new StatusPageViewModel(
        Text("Ctl_SiteAccountEmail_LinkInvalid"),
        Text("Ctl_SiteAccountEmail_LinkInvalidBody"),
        Text("DashboardLayout_AccountSecurity"),
        "/account/security",
        StatusTone.Warning));

    // ───────────── Helpers ─────────────

    private async Task<AccountSecurityViewModel> BuildModelAsync(ApplicationUser user, bool required)
        => new(
            AccountName(user),
            user.TwoFactorEnabled,
            await twoFactor.HasPendingSetupAsync(user),
            await twoFactor.CountRecoveryCodesAsync(user),
            required);

    private static string AccountName(ApplicationUser user) => user.Email ?? user.UserName ?? "user";

    /// <summary>The current password, through the security-check counter and the lockout; refused: the toast is set.</summary>
    private async Task<bool> CurrentPasswordAcceptedAsync(ApplicationUser user, string? currentPassword, CancellationToken ct)
    {
        var check = await twoFactor.CheckCurrentPasswordAsync(user, currentPassword, ct);
        if (check != TwoFactorOutcome.Done)
            NotifyPasswordRefused(check == TwoFactorOutcome.LockedOut);
        return check == TwoFactorOutcome.Done;
    }

    private async Task<IActionResult> ShowRecoveryCodesAsync(ApplicationUser user, string[] codes, string successKey)
    {
        var model = await BuildModelAsync(user, required: false) with { NewRecoveryCodes = codes };
        ViewData["SuccessMessage"] = Text(successKey);
        return View("Index", model);
    }

    /// <summary>
    /// A refused 2FA change: back to the page with the notice that fits the reason (<paramref name="messageKey"/> for a
    /// wrong code or a setup that has to start again).
    /// </summary>
    private RedirectToActionResult Refused(TwoFactorOutcome outcome, string messageKey)
    {
        switch (outcome)
        {
            case TwoFactorOutcome.AlreadyInThatState:
                break;
            case TwoFactorOutcome.LockedOut:
                Notify(Text("Ctl_SiteAccount_AccountTemporarilyLockedDueToMultiple"), ToastKind.Error);
                break;
            case TwoFactorOutcome.NotSaved:
                Notify(Text("Identity_DefaultError"), ToastKind.Error);
                break;
            case TwoFactorOutcome.NoPendingSetup:
                Notify(Text(messageKey), ToastKind.Warning);
                break;
            default:
                Notify(Text(messageKey), ToastKind.Error);
                break;
        }
        return RedirectToAction(nameof(Index));
    }
}
