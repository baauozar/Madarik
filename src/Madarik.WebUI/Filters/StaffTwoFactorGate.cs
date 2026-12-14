using System.Security.Claims;
using Madarik.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Madarik.WebUI.Filters;

/// <summary>
/// The staff 2FA rule with the enforcement switch applied, for the hub policy, the hub filter and the layouts
/// (which skip the live-connection scripts when this returns true, so the browser never tries a refused connection).
/// It never trusts the amr=mfa claim: an open hub connection keeps the claims it was opened with, so after 2FA is turned
/// off that claim would keep passing. The account is read instead (its "2FA on" answer is cached for a minute), and the
/// layouts ask the same question as negotiate, so a page never loads scripts for a connection that would be refused.
/// Scoped: it uses the request's UserManager.
/// </summary>
public sealed class StaffTwoFactorGate(
    IConfiguration configuration,
    IWebHostEnvironment environment,
    UserManager<ApplicationUser> userManager,
    TwoFactorStatusCache twoFactorStatus)
{
    /// <summary>True when enforcement is on and the user is an admin or instructor whose account has no 2FA.</summary>
    public async Task<bool> MustTurnItOnAsync(ClaimsPrincipal? user)
        => StaffTwoFactorRule.IsEnforced(configuration, environment) &&
           await StaffTwoFactorRule.MustTurnItOnAsync(user, userManager, twoFactorStatus, trustSignInClaim: false);
}
