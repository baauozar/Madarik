using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Controllers;

/// <summary>
/// Shared by the account controllers (sign-in, registration, password recovery).
/// All the views are in Views/Account, so the other controllers use AccountView.
/// </summary>
public abstract class AccountControllerBase : MadarikControllerBase
{
    protected const string AccountViews = "~/Views/Account/";

    protected ViewResult AccountView(string viewName, object? model = null)
        => View($"{AccountViews}{viewName}.cshtml", model);

    /// <summary>
    /// A refused form page: the reason shows once, as a toast (role alert, so a screen reader announces it). No inline summary repeats it.
    /// </summary>
    protected void Refuse(string message, ToastKind kind = ToastKind.Error)
    {
        ModelState.AddModelError(string.Empty, message);
        Notify(message, kind);
        ViewData["ToastCarriesReason"] = true; // the views then skip the inline summary: the same sentence once, not twice
    }

    /// <summary>
    /// The reason shown in the form itself, above the fields, with no toast: for answers the person must read before the
    /// next try (attempts left, a pause), which a toast in a far corner of the page, or over the header on a phone, hides.
    /// </summary>
    protected void RefuseInForm(string message)
        => ModelState.AddModelError(string.Empty, message);

    /// <summary>Several reasons (password rules): all are listed inline, the toast carries the one reason or points at the list.</summary>
    protected void RefuseAll(IReadOnlyList<string> messages)
    {
        foreach (var message in messages)
            ModelState.AddModelError(string.Empty, message);
        if (messages.Count == 0)
            return;
        Notify(messages.Count == 1 ? messages[0] : Text("Toast_SeeReasons"), ToastKind.Error);
        ViewData["ToastCarriesReason"] = messages.Count == 1; // several reasons stay listed inline
    }

    protected string? GetSafeReturnUrl(string? returnUrl)
        => !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;

    protected IActionResult RedirectToDashboardByRole()
    {
        if (User.IsInRole(AppRoles.Admin))
            return RedirectToAction("Index", "Dashboard", new { area = "Admin" });

        if (User.IsInRole(AppRoles.Instructor))
            return RedirectToAction("Index", "Dashboard", new { area = "Instructor" });

        return RedirectToAction("Index", "Dashboard", new { area = "Student" });
    }
}
