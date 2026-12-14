using System.Security.Claims;
using Madarik.Application.Common.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Madarik.Infrastructure.Identity;

/// <summary>Adds the person's full names (<see cref="PersonNameClaims"/>) to the principal Identity builds.</summary>
public sealed class PersonNameClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (!string.IsNullOrWhiteSpace(user.FullNameEn))
            identity.AddClaim(new Claim(PersonNameClaims.NameEn, user.FullNameEn.Trim()));
        if (!string.IsNullOrWhiteSpace(user.FullNameAr))
            identity.AddClaim(new Claim(PersonNameClaims.NameAr, user.FullNameAr.Trim()));
        return identity;
    }
}
