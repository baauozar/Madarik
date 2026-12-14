using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Student;
using Madarik.Infrastructure.Identity;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed record StudentProfilePageViewModel(
    string FullNameEn,
    string FullNameAr,
    string Email,
    bool IsTwoFactorEnabled,
    string AuthenticatorSharedKey,
    IReadOnlyList<StudentOrderInvoiceItemDto> Invoices);

public sealed class ProfileController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    TwoFactorService twoFactor,
    Mediator.ISender sender,
    ICurrentUser currentUser) : StudentBaseController
{
    [HttpGet("/student/profile")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return RedirectToAction("Login", "Account", new { area = "" });

        // Two-factor authentication lives at /account/security; we no longer generate a TOTP key here (a GET used to write to the database)
        var orders = await sender.Send(new GetMyOrdersQuery(), ct);

        return View(new StudentProfilePageViewModel(
            user.FullNameEn,
            user.FullNameAr,
            user.Email ?? string.Empty,
            user.TwoFactorEnabled,
            string.Empty,
            orders));
    }

    [HttpPost("/student/profile/update-name")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateName(string fullNameEn, string fullNameAr, CancellationToken ct)
    {
        // The cookie is re-issued below with the account's current security stamp, so it must carry that stamp now: an old
        // copy of the cookie (the stamp rotated by a password reset or change, or a sign-out) would otherwise come back
        // with a fresh stamp and outlive the step its owner took to end it. Identity checks the stamp only every few
        // minutes, so this request checks it itself.
        if (await signInManager.ValidateSecurityStampAsync(User) is null)
        {
            await signInManager.SignOutAsync();
            return RedirectToAction("Login", "Account", new { area = "" });
        }

        // Validation (both names required, 150 characters at most) is in UpdateMyNameCommandValidator; the new name reaches the courses
        // in progress only, so certificates already issued do not change.
        if (await sender.Send(new UpdateMyNameCommand(fullNameEn ?? string.Empty, fullNameAr ?? string.Empty), ct))
        {
            // The sidebar reads the name from the cookie: refresh it now (it keeps the session start time and the "amr"
            // claim; the staff 2FA rule falls back to the account's TwoFactorEnabled anyway). The command saved the user
            // through this request's AppDbContext, so FindByIdAsync (DbSet.FindAsync) returns the tracked entity without
            // a second database round trip.
            if (await userManager.FindByIdAsync(currentUser.UserId ?? string.Empty) is { } user)
                await signInManager.RefreshSignInAsync(user);
            Notify(Text("Ctl_StudentProfile_AcademicNameUpdatedForActiveCourses"));
        }

        return RedirectToAction(nameof(Index));
    }

    // Changing the password moved to /account/security (AccountSecurityController) for every role
    [HttpPost("/student/profile/change-password")]
    public IActionResult LegacyChangePassword() => Redirect("/account/security");

    // Two-factor authentication moved to /account/security (AccountSecurityController) so it works for every role
    [HttpPost("/student/profile/enable-2fa")]
    [HttpPost("/student/profile/disable-2fa")]
    public IActionResult LegacyTwoFactor() => Redirect("/account/security");

    /// <summary>
    /// Delete the account (the right to erasure). The password is required and wrong attempts count toward the lockout, and so is the app code if 2FA is on,
    /// so that someone who finds an open session cannot delete it. The erasure itself is in DeleteMyAccountCommandHandler.
    /// </summary>
    [HttpPost("/student/profile/delete-account")]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAccount(string currentPassword, string? twoFactorCode, bool confirmDeletion, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(currentUser.UserId ?? string.Empty);
        if (user is null)
            return RedirectToAction("Login", "Account", new { area = "" });

        if (!confirmDeletion)
        {
            Notify(Text("Ctl_StudentProfile_ConfirmDeletion"), ToastKind.Warning);
            return RedirectToAction(nameof(Index));
        }

        if (!await ConfirmedItIsTheOwnerAsync(user, currentPassword, twoFactorCode, ct))
            return RedirectToAction(nameof(Index));

        var outcome = await sender.Send(new DeleteMyAccountCommand(), ct);
        switch (outcome.Outcome)
        {
            case DeleteMyAccountOutcome.Done:
                await signInManager.SignOutAsync();
                TempData[AccountSecurityController.AccountDeletedFlag] = "1";
                return Redirect("/account/deleted");
            case DeleteMyAccountOutcome.NotAllowed:
                Notify(Text("Ctl_StudentProfile_DeleteNotAllowed"), ToastKind.Warning);
                break;
            default:
                Notify(Text("Ctl_StudentProfile_DeleteFailed"), ToastKind.Error);
                break;
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// The current password (checked with the lockout), and a current app code when 2FA is on (a wrong one counts toward
    /// the lockout too). Refused: the toast is set.
    /// </summary>
    private async Task<bool> ConfirmedItIsTheOwnerAsync(ApplicationUser user, string? currentPassword, string? twoFactorCode, CancellationToken ct)
    {
        var check = await twoFactor.CheckCurrentPasswordAsync(user, currentPassword, ct);
        if (check != TwoFactorOutcome.Done)
        {
            NotifyPasswordRefused(check == TwoFactorOutcome.LockedOut);
            return false;
        }

        if (user.TwoFactorEnabled && !await twoFactor.ConfirmWithAuthenticatorCodeAsync(user, twoFactorCode, ct))
        {
            Notify(Text("Ctl_StudentProfile_InvalidTwoFactorCode"), ToastKind.Error);
            return false;
        }
        return true;
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [HttpGet("/student/profile/export-data")]
    public async Task<IActionResult> ExportMyDataJson(CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return NotFound();

        var learning = await sender.Send(new GetMyLearningDataExportQuery(), ct);

        var payload = new
        {
            ExportedAtUtc = UtcNow,
            Profile = new
            {
                user.Id,
                user.Email,
                user.FullNameEn,
                user.FullNameAr,
                user.TwoFactorEnabled,
                user.CreatedAtUtc
            },
            learning.Enrollments,
            learning.StudyNotes,
            learning.CapstoneSubmissions,
            learning.SavedCourses,
            learning.WeeklyGoalDays,
            learning.Notices,
            learning.ReportsFiled,
            learning.Messages,
            learning.StaffEmails
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(
            payload,
            new JsonSerializerOptions { WriteIndented = true });

        return File(jsonBytes, "application/json; charset=utf-8", $"madarik-account-data-{UtcNow:yyyyMMdd}.json");
    }

}
