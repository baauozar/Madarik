using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

public sealed class IdentityRoleService(UserManager<ApplicationUser> userManager, TimeProvider clock) : IIdentityRoleService
{
    public async Task PromoteToInstructorAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            throw new NotFoundException(nameof(ApplicationUser), userId);

        // The Identity result is checked: a silent refusal used to leave the request accepted and the account without the role. A grant keeps the security stamp:
        // the 2-minute stamp check re-reads the roles into the cookie, and rotating it signed the new instructor out everywhere.
        if (!await userManager.IsInRoleAsync(user, AppRoles.Instructor))
            IdentityResults.Check(await userManager.AddToRoleAsync(user, AppRoles.Instructor));
    }

    public async Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default)
        => await userManager.FindByIdAsync(userId) is { EmailConfirmed: true };

    public async Task<IdentityUserSummary?> AddToRoleAsync(string userId, string role, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || await userManager.IsInRoleAsync(user, role))
            return null;

        // A grant adds rights only: no stamp rotation (the next stamp check brings the role into the cookie).
        IdentityResults.Check(await userManager.AddToRoleAsync(user, role));
        return ToSummary(user);
    }

    public async Task<IdentityUserSummary?> RemoveFromRoleAsync(string userId, string role, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !await userManager.IsInRoleAsync(user, role))
            return null;

        // A removal takes rights away: the stamp changes so other devices lose the role at their next check.
        IdentityResults.Check(await userManager.RemoveFromRoleAsync(user, role));
        IdentityResults.Check(await userManager.UpdateSecurityStampAsync(user));
        return ToSummary(user);
    }

    public async Task<int> CountUnlockedInRoleAsync(string role, string? exceptUserId = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        return (await userManager.GetUsersInRoleAsync(role))
            .Count(u => !string.Equals(u.Id, exceptUserId, StringComparison.Ordinal) && (u.LockoutEnd is null || u.LockoutEnd <= now));
    }

    private static IdentityUserSummary ToSummary(ApplicationUser user)
        => new(user.Id, user.Email ?? user.UserName ?? user.Id, user.FullNameEn, user.FullNameAr);
}
