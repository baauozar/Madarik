// Forgot password + setting a new password from the email link. The rules are in Features/Account.
using Madarik.Application.Features.Account;
using Madarik.Infrastructure.Identity;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class PasswordResetController(
    ISender sender,
    EmailLinkBaseUrl linkBase,
    UserManager<ApplicationUser> userManager,
    KnownDeviceCookie knownDevices) : AccountControllerBase
{
    [HttpGet("/account/forgot-password")]
    [ShowsHumanCheck]
    public IActionResult ForgotPassword() => AccountView("ForgotPassword", new ForgotPasswordViewModel());

    [HttpPost("/account/forgot-password")]
    [UniformResponseTime]
    [RequireHumanCheck(HumanCheckActions.AccountRecovery, AccountViews + "ForgotPassword.cshtml")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            Notify(Text("Toast_FixFields"), ToastKind.Error);
            return AccountView("ForgotPassword", model);
        }

        if (string.IsNullOrWhiteSpace(model.WebsiteHoneypot))
            await sender.Send(new RequestPasswordResetCommand(model.Email, linkBase.For(Request)), ct);

        // Always the same response (prevents revealing which emails are registered)
        Notify(Text("Toast_ResetLinkSent"), ToastKind.Info);
        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SitePasswordReset_CheckYourInbox"),
            Text("Ctl_SitePasswordReset_IfThatEmailIsRegisteredYou"),
            Text("Ctl_SitePasswordReset_BackToSignIn"),
            "/account/login",
            StatusTone.Info));
    }

    /// <summary>
    /// The page asks for the owner's name and the terms only when the link is live and activates an account never
    /// activated: without the mailed link the page is the same for every address. The lookup makes a registered address
    /// cost more than an unknown one, so this page also answers no sooner than the uniform time.
    /// </summary>
    [HttpGet("/account/reset-password")]
    [UniformResponseTime]
    public async Task<IActionResult> ResetPassword(string? email, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code))
            return RedirectToAction(nameof(ForgotPassword));

        return AccountView("ResetPassword", new ResetPasswordViewModel
        {
            Email = email,
            Token = code,
            NeedsOwnerDetails = await sender.Send(new ResetLinkActivatesAccountQuery(email, code), ct)
        });
    }

    [HttpPost("/account/reset-password")]
    [UniformResponseTime]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model, CancellationToken ct)
    {
        // Decided from the link again, never from the post: the same page comes back if anything is refused.
        model.NeedsOwnerDetails = await sender.Send(new ResetLinkActivatesAccountQuery(model.Email, model.Token), ct);
        CheckOwnerDetails(model);
        if (!ModelState.IsValid)
        {
            Notify(Text("Toast_FixFields"), ToastKind.Error);
            return AccountView("ResetPassword", model);
        }

        var result = await sender.Send(new ResetPasswordCommand(model.Email, model.Token, model.NewPassword)
        {
            FullName = model.NeedsOwnerDetails ? model.FullName ?? string.Empty : null,
            AcceptedTerms = model.NeedsOwnerDetails && model.AcceptTerms
        }, ct);
        if (result.NeedsOwnerDetails)
        {
            // The account was found unactivated only now (between the two checks): the form asks for the details.
            model.NeedsOwnerDetails = true;
            CheckOwnerDetails(model);
            Notify(Text("Toast_FixFields"), ToastKind.Error);
            return AccountView("ResetPassword", model);
        }
        if (!result.Succeeded)
        {
            RefuseAll(result.Errors);
            return AccountView("ResetPassword", model);
        }

        // The reset proved the mailbox: this browser becomes a known device for the account, so it signs in on its own
        // counter even while a stranger keeps the address paused (the owner may be on a new phone).
        if (result.UserId is not null && await userManager.FindByIdAsync(result.UserId) is { } user)
            knownDevices.Remember(HttpContext, user);

        Notify(Text("Toast_PasswordChanged"));
        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SitePasswordReset_PasswordUpdated"),
            Text("Ctl_SitePasswordReset_YourNewPasswordIsSavedSign"),
            Text("AccountLogin_SignIn2"),
            "/account/login"));
    }

    /// <summary>
    /// The name and the age and terms checkbox count only on a link that activates the account; anything posted for
    /// them otherwise is ignored, so a stray value can never refuse an ordinary reset.
    /// </summary>
    private void CheckOwnerDetails(ResetPasswordViewModel model)
    {
        if (!model.NeedsOwnerDetails)
        {
            ModelState.Remove(nameof(model.FullName));
            ModelState.Remove(nameof(model.AcceptTerms));
            return;
        }

        // One message per field: a message the binder already added stays the only one.
        bool HasError(string key) => ModelState[key]?.Errors.Count > 0;

        if (string.IsNullOrWhiteSpace(model.FullName) && !HasError(nameof(model.FullName)))
            ModelState.AddModelError(nameof(model.FullName), Text("Val_FullNameRequired"));
        if (!model.AcceptTerms && !HasError(nameof(model.AcceptTerms)))
            ModelState.AddModelError(nameof(model.AcceptTerms), Text("AccountRegister_AcceptTermsRequired"));
    }
}
