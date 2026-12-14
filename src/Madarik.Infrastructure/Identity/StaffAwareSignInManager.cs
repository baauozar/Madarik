using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// Staff always enter a two-factor code: a browser remembered while the account was still a student does not let an
/// instructor or admin sign in with the password alone (staff are never offered "trust this browser").
/// </summary>
public sealed class StaffAwareSignInManager(
    UserManager<ApplicationUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<ApplicationUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<ApplicationUser> confirmation)
    : SignInManager<ApplicationUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> IsTwoFactorClientRememberedAsync(ApplicationUser user)
    {
        if (await UserManager.IsInRoleAsync(user, AppRoles.Admin) || await UserManager.IsInRoleAsync(user, AppRoles.Instructor))
            return false;
        return await base.IsTwoFactorClientRememberedAsync(user);
    }
}
