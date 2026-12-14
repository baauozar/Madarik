using Madarik.Application.Features.Admin;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>
/// The users screen: every operation = one Command in Application (UserRoleCommands / UserAccountCommands).
/// The controller only turns the result into a notice and redirects.
/// </summary>
public sealed class UsersController(Mediator.ISender sender) : AdminBaseController
{
    [HttpGet("/admin/users")]
    public async Task<IActionResult> Index([FromQuery] string? q, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        ViewData["Search"] = q;
        return View(await sender.Send(new GetAdminUsersQuery(q, page), ct));
    }

    [HttpPost("/admin/users/assign-role")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignRole(string userId, string roleName, CancellationToken ct)
    {
        // Validation + creating the instructor profile + activity log + refreshing the cookie, all inside AssignUserRoleCommand
        var email = await sender.Send(new AssignUserRoleCommand(userId ?? "", roleName ?? ""), ct);
        Notify(email is null
            ? Text("Ctl_AdminUsers_AssignRoleFailed")
            : Text("Ctl_AdminUsers_RoleAssigned", roleName, email),
            email is null ? ToastKind.Warning : ToastKind.Success);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/users/remove-role")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveRole(string userId, string roleName, CancellationToken ct)
    {
        var email = await sender.Send(new RemoveUserRoleCommand(userId ?? "", roleName ?? ""), ct);
        Notify(email is null
            ? Text("Ctl_AdminUsers_RemoveRoleFailed")
            : Text("Ctl_AdminUsers_RoleRemoved", roleName, email),
            email is null ? ToastKind.Warning : ToastKind.Success);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/users/confirm-email")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmEmail(string userId, CancellationToken ct)
    {
        var result = await sender.Send(new ConfirmUserEmailCommand(userId ?? ""), ct);
        if (result.Outcome == UserAccountOutcome.Done)
            Notify(Text("Ctl_AdminUsers_EmailConfirmedFor", result.Email));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/users/reset-2fa")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetTwoFactor(string userId, CancellationToken ct)
    {
        var result = await sender.Send(new ResetUserTwoFactorCommand(userId ?? ""), ct);
        switch (result.Outcome)
        {
            case UserAccountOutcome.Done:
                Notify(Text("Ctl_AdminUsers_TwoFactorResetForTheyMust", result.Email));
                break;
            case UserAccountOutcome.ProtectedAccount:
                Notify(Text("Ctl_AdminUsers_ResetOwnTwoFactorOnSecurityPage"), ToastKind.Warning);
                break;
            case UserAccountOutcome.AdminAccount:
                Notify(Text("Ctl_AdminUsers_RemoveAdminRoleFirst"), ToastKind.Warning);
                break;
            case UserAccountOutcome.NotSaved:
                Notify(Text("Identity_DefaultError"), ToastKind.Error);
                break;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/users/toggle-lockout")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleLockout(string userId, bool lockAccount, CancellationToken ct)
    {
        var result = await sender.Send(new SetUserLockoutCommand(userId ?? "", lockAccount), ct);
        switch (result.Outcome)
        {
            case UserAccountOutcome.ProtectedAccount:
                Notify(Text("Ctl_AdminUsers_YouCannotLockYourOwnActive"), ToastKind.Warning);
                break;
            case UserAccountOutcome.AdminAccount:
                Notify(Text("Ctl_AdminUsers_RemoveAdminRoleFirst"), ToastKind.Warning);
                break;
            case UserAccountOutcome.NotSaved:
                Notify(Text("Identity_DefaultError"), ToastKind.Error);
                break;
            case UserAccountOutcome.Done when lockAccount:
                Notify(Text("Ctl_AdminUsers_AccountLocked", result.Email));
                break;
            case UserAccountOutcome.Done:
                Notify(Text("Ctl_AdminUsers_AccountUnlocked", result.Email));
                break;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/users/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUser(string userId, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteUserAccountCommand(userId ?? ""), ct);
        switch (result.Outcome)
        {
            case UserAccountOutcome.Done:
                Notify(Text("Ctl_AdminUsers_AccountDeleted", result.Email));
                break;
            case UserAccountOutcome.ProtectedAccount:
                Notify(Text("Ctl_AdminUsers_AdminAccountsIncludingYoursCannotBe"), ToastKind.Warning);
                break;
            case UserAccountOutcome.HasHistory:
                Notify(Text("Ctl_AdminUsers_ThisAccountHasOrdersEnrollmentsOr"), ToastKind.Warning);
                break;
            case UserAccountOutcome.Blocked:
                Notify(Text("Ctl_AdminUsers_RelatedRecordsPreventDeletingThisAccount"), ToastKind.Warning);
                break;
        }
        return RedirectToAction(nameof(Index));
    }
}
