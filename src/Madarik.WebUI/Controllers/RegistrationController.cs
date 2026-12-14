// Create an account (student + an optional request to join the teaching staff) and email confirmation. The rules are in Features/Account.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Account;
using Madarik.Domain.Constants;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class RegistrationController(
    ISender sender,
    EmailLinkBaseUrl linkBase,
    IWebHostEnvironment environment) : AccountControllerBase
{
    [HttpGet("/account/register")]
    [ShowsHumanCheck]
    public IActionResult Register(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToDashboardByRole();

        return AccountView("Register", new RegisterViewModel { ReturnUrl = GetSafeReturnUrl(returnUrl) });
    }

    [HttpPost("/account/register")]
    [UniformResponseTime]
    [RequireHumanCheck(HumanCheckActions.Register, AccountViews + "Register.cshtml")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
    {
        model.ReturnUrl = GetSafeReturnUrl(model.ReturnUrl);

        var wantsInstructor = string.Equals(model.SelectedRole, AppRoles.Instructor, StringComparison.OrdinalIgnoreCase);

        // Honeypot: the field is hidden from people, so a filled one is a bot. It gets the very same answer as a real sign-up
        // (toast, address in TempData, redirect to the confirmation page; UniformResponseTime evens out the timing) without an
        // account or mail, so it cannot tell it was caught.
        if (!string.IsNullOrWhiteSpace(model.WebsiteHoneypot))
        {
            Notify(Text("Toast_AccountCreated"));
            if (!string.IsNullOrWhiteSpace(model.Email))
                TempData[RegisteredEmailKey] = model.Email.Trim();
            return RedirectToAction(nameof(RegisterConfirmation), new { applied = wantsInstructor });
        }

        // The instructor option needs a title and a bio: the account used to be created silently as a student if they were left empty.
        if (wantsInstructor)
        {
            if (string.IsNullOrWhiteSpace(model.InstructorTitleEn))
                ModelState.AddModelError(nameof(model.InstructorTitleEn), Text("Val_InstructorTitleRequired"));
            if (string.IsNullOrWhiteSpace(model.InstructorBioEn))
                ModelState.AddModelError(nameof(model.InstructorBioEn), Text("Val_InstructorBioRequired"));
        }

        if (!model.AcceptTerms)
            ModelState.AddModelError(nameof(model.AcceptTerms), Text("AccountRegister_AcceptTermsRequired"));

        if (!ModelState.IsValid)
        {
            Notify(Text("Toast_FixFields"), ToastKind.Error);
            return AccountView("Register", model);
        }

        var result = await sender.Send(new RegisterAccountCommand(
            model.Email,
            model.Password,
            model.FullName,
            null, // one name at sign-up: the command stores it for both languages until the profile adds the other
            wantsInstructor
                ? new TeachingApplicationInput(model.InstructorTitleEn!, model.InstructorTitleAr, model.InstructorBioEn!, model.InstructorBioAr)
                : null,
            linkBase.For(Request),
            model.AcceptTerms)
        {
            // The same IPv4 address or IPv6 /64 the rate limiter uses (after the trusted forwarded headers).
            ClientNetwork = SecuritySanitizer.GetRateLimitPartition(HttpContext)
        }, ct);

        if (result.Succeeded)
        {
            Notify(Text("Toast_AccountCreated"));
            TempData[RegisteredEmailKey] = result.Email;
            return RedirectToAction(nameof(RegisterConfirmation), new { applied = result.AppliedToTeach });
        }

        if (result.PausedForSeconds is { } wait)
        {
            var (key, minutes) = PausedMessageFor(wait);
            Refuse(Text(key, minutes), ToastKind.Warning);
        }

        RefuseAll(result.Errors);

        return AccountView("Register", model);
    }

    /// <summary>
    /// The address the visitor just typed, carried to the confirmation page in TempData, never in the URL: a URL could
    /// put any text on the page (?email=...) and would leave the address in history, logs and Referer headers.
    /// </summary>
    public const string RegisteredEmailKey = "RegisteredEmail";

    [HttpGet("/account/register-confirmation")]
    public IActionResult RegisterConfirmation(bool applied = false)
    {
        var email = TempData[RegisteredEmailKey] as string;
        var hint = environment.IsDevelopment()
            ? Text("Ctl_SiteRegistration_DevelopmentModeEmailsAreNotSent")
            : null;

        var message = string.IsNullOrWhiteSpace(email)
            ? Text("Ctl_SiteRegistration_WeSentAnActivationLink")
            : Text("Ctl_SiteRegistration_WeSentAnActivationLinkTo", email);

        if (applied)
        {
            message += Text("Ctl_SiteRegistration_YourTeachingApplicationWasReceivedAnd");
        }

        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SitePasswordReset_CheckYourInbox"),
            message,
            Text("Ctl_SiteRegistration_GoToSignIn"),
            "/account/login",
            StatusTone.Info,
            Text("Ctl_SiteRegistration_DidnTGetIt"),
            "/account/login#resend",
            hint));
    }

    /// <summary>
    /// The link opens a page with a confirm button and does not activate the account by itself: link scanners in mail clients open links automatically,
    /// so someone who registered with another person's email would get the account activated without the email owner pressing anything.
    /// </summary>
    [HttpGet("/account/confirm-email")]
    public IActionResult ConfirmEmail(string? userId, string? code)
        => IsWellFormedLink(userId, code)
            ? AccountView("ConfirmEmail", new ConfirmEmailViewModel(userId!, code!))
            : InvalidActivationLink();

    /// <summary>
    /// The code is an unguessable token, so this POST takes the general "forms" limit, not the 5-a-minute "auth" bucket
    /// it would otherwise share with sign-in: a class confirming at once behind one address must not lock its sign-ins.
    /// The password chosen at sign-up is asked too, and only after the link is accepted: anyone can sign up with another
    /// person's address, and the owner pressing the button must never activate a stranger's password on their email.
    /// Success redirects (PRG), so a reload does not post the code again.
    /// </summary>
    [HttpPost("/account/confirm-email")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmEmailPost(string? userId, string? code, string? password, CancellationToken ct)
    {
        if (!IsWellFormedLink(userId, code))
            return InvalidActivationLink();

        if (string.IsNullOrEmpty(password) || password.Length > PasswordRules.MaxLength)
            return ConfirmEmailRefused(userId!, code!, Text("Ctl_SiteRegistration_EnterSignUpPassword"));

        switch (await sender.Send(new ConfirmEmailCommand(userId!, code!, password), ct))
        {
            case ConfirmEmailOutcome.Confirmed:
                Notify(Text("Toast_EmailConfirmed"));
                return RedirectToAction(nameof(EmailConfirmed));
            case ConfirmEmailOutcome.WrongPassword:
                return ConfirmEmailRefused(userId!, code!, Text("Ctl_SiteRegistration_SignUpPasswordDoesNotMatch"));
            default:
                return InvalidActivationLink();
        }
    }

    /// <summary>The confirm page again, with the reason as a toast and on the password field.</summary>
    private ViewResult ConfirmEmailRefused(string userId, string code, string reason)
    {
        ModelState.AddModelError("password", reason);
        Notify(reason, ToastKind.Error);
        return AccountView("ConfirmEmail", new ConfirmEmailViewModel(userId, code));
    }

    /// <summary>Where a confirmation lands; it says nothing about which account, so anyone may open it.</summary>
    [HttpGet("/account/email-confirmed")]
    public IActionResult EmailConfirmed()
        => View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SiteRegistration_YourAccountIsActive"),
            Text("Ctl_SiteRegistration_YourEmailWasConfirmedYouCan"),
            Text("AccountLogin_SignIn2"),
            "/account/login"));

    private static bool IsWellFormedLink(string? userId, string? code)
        => !string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(code)
           && userId.Length <= 450 && code.Length <= 2048;

    private ViewResult InvalidActivationLink()
    {
        Notify(Text("Toast_LinkInvalid"), ToastKind.Error);
        return View("StatusPage", new StatusPageViewModel(
            Text("Ctl_SiteRegistration_InvalidActivationLink"),
            Text("Ctl_SiteRegistration_ThisLinkHasExpiredOrWas"),
            Text("Ctl_SiteRegistration_RequestANewLink"),
            "/account/login#resend",
            StatusTone.Danger));
    }

    [HttpPost("/account/resend-confirmation")]
    [UniformResponseTime]
    [RequireHumanCheck(HumanCheckActions.ResendConfirmation, RedirectTo = "/account/login#resend")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendConfirmation([FromForm] string? email, [FromForm] string? websiteHoneypot, CancellationToken ct)
    {
        var trimmed = email?.Trim();
        if (string.IsNullOrWhiteSpace(websiteHoneypot) && LooksLikeEmail(trimmed))
            await sender.Send(new ResendEmailConfirmationCommand(trimmed!, linkBase.For(Request)), ct);

        // Always the same response (prevents revealing which emails are registered)
        Notify(Text("Toast_ConfirmationResent"), ToastKind.Info);
        if (LooksLikeEmail(trimmed)) TempData[RegisteredEmailKey] = trimmed;
        return RedirectToAction(nameof(RegisterConfirmation));
    }

    /// <summary>The sign-up pause message key and its minutes, rounded up so the visitor never retries too early.</summary>
    public static (string Key, int Minutes) PausedMessageFor(int seconds)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(seconds / 60.0));
        return (ArabicPlural.Pick(minutes,
            "AccountRegister_PausedOne", "AccountRegister_PausedTwo", "AccountRegister_PausedFew", "AccountRegister_PausedMany"), minutes);
    }

    /// <summary>A light check so a wrong input does not turn into a validation message; the validator in Application is the reference.</summary>
    private static bool LooksLikeEmail(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && value.IndexOf('@') is > 0 and var at && at < value.Length - 1;
}

public sealed record ConfirmEmailViewModel(string UserId, string Code);
