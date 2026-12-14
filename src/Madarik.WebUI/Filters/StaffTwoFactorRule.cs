using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Madarik.WebUI.Filters;

/// <summary>
/// One staff 2FA rule for the MVC filter and the hub filter.
/// Security:EnforceStaffTwoFactor; when unset: on outside Development, off in Development.
/// </summary>
public static class StaffTwoFactorRule
{
    public static bool IsEnforced(IConfiguration configuration, IWebHostEnvironment environment)
        => configuration.GetValue<bool?>("Security:EnforceStaffTwoFactor") ?? !environment.IsDevelopment();

    /// <summary>
    /// True for an admin or instructor whose account has no 2FA. The account's "2FA on" answer is remembered for a minute
    /// (<see cref="TwoFactorStatusCache"/>).
    /// </summary>
    /// <param name="trustSignInClaim">
    /// Pages pass true: signing in through 2FA adds "amr=mfa", so that common case needs no database read, and a page
    /// request carries a cookie that the security-stamp check replaces or ends after 2FA is turned off. Hubs pass false:
    /// a connection keeps the claims it was opened with for as long as it stays open, so they ask the account instead.
    /// </param>
    public static async Task<bool> MustTurnItOnAsync(
        ClaimsPrincipal? user, UserManager<ApplicationUser> userManager, TwoFactorStatusCache twoFactorStatus, bool trustSignInClaim)
    {
        if (user?.Identity?.IsAuthenticated != true ||
            !(user.IsInRole(AppRoles.Admin) || user.IsInRole(AppRoles.Instructor)) ||
            (trustSignInClaim && user.HasClaim("amr", "mfa")))
            return false;

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId) || twoFactorStatus.IsKnownEnabled(userId))
            return false;

        var generation = twoFactorStatus.Generation;
        var account = await userManager.FindByIdAsync(userId);
        if (account is null)
            return false;
        if (!account.TwoFactorEnabled)
            return true;

        twoFactorStatus.RememberEnabled(userId, generation);
        return false;
    }

    /// <summary>The staff workspaces (Admin and Instructor areas). Public pages such as /instructors and the Student area are not.</summary>
    public static bool IsStaffArea(string? area)
        => string.Equals(area, "Admin", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(area, "Instructor", StringComparison.OrdinalIgnoreCase);
}
