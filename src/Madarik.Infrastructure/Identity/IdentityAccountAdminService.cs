using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

public sealed class IdentityAccountAdminService(
    UserManager<ApplicationUser> userManager,
    AppDbContext dbContext,
    TimeProvider clock,
    TwoFactorStatusCache twoFactorStatus) : IIdentityAccountAdminService
{
    public async Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        // Accounts deleted by their owners (AnonymizeAsync) are empty rows with nothing to manage.
        var live = dbContext.Users.AsNoTracking()
            .Where(u => u.Email == null || !u.Email.EndsWith(ErasedPerson.ErasedEmailDomain));

        var totalAccounts = await live.CountAsync(ct);
        // Only accounts that were ever locked carry a date; comparing in memory keeps the query portable
        // (SQLite cannot compare DateTimeOffset values).
        var lockedAccounts = (await live.Where(u => u.LockoutEnd != null).Select(u => u.LockoutEnd!.Value).ToListAsync(ct))
            .Count(end => end > now);
        var adminAccounts = await (
            from ur in dbContext.UserRoles.AsNoTracking()
            join r in dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where r.Name == AppRoles.Admin
            select ur.UserId).Distinct().CountAsync(ct);

        var matching = live;
        if (!string.IsNullOrWhiteSpace(search))
            matching = matching.Where(u => (u.Email != null && u.Email.Contains(search)) ||
                                           u.FullNameEn.Contains(search) || u.FullNameAr.Contains(search));

        var window = await matching.CountPageAsync(page, pageSize, ct);
        var users = await matching
            .OrderByDescending(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Page(window)
            .Select(u => new
            {
                u.Id,
                u.FullNameEn,
                u.FullNameAr,
                Email = u.Email ?? string.Empty,
                u.LockoutEnd,
                u.AccessFailedCount,
                u.CreatedAtUtc,
                u.TwoFactorEnabled,
                u.EmailConfirmed
            })
            .ToListAsync(ct);

        // Roles for the displayed page only, in one query (not one query per user).
        var ids = users.Select(u => u.Id).ToList();
        var roles = await (
            from ur in dbContext.UserRoles.AsNoTracking()
            join r in dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ids.Contains(ur.UserId)
            select new { ur.UserId, RoleName = r.Name ?? string.Empty }
        ).ToListAsync(ct);

        var rolesByUser = roles
            .GroupBy(x => x.UserId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.RoleName).OrderBy(n => n).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var items = users.Select(u => new AdminUserListItemDto(
                u.Id, u.FullNameEn, u.FullNameAr, u.Email,
                rolesByUser.TryGetValue(u.Id, out var r) ? r : Array.Empty<string>(),
                u.LockoutEnd.HasValue && u.LockoutEnd.Value > now,
                u.AccessFailedCount, u.LockoutEnd, u.CreatedAtUtc, u.TwoFactorEnabled, u.EmailConfirmed))
            .ToList();

        return new AdminUsersPageDto(items, window.Page, window.TotalPages, window.Total, totalAccounts, lockedAccounts, adminAccounts);
    }

    public async Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
        => await userManager.FindByIdAsync(userId) is { } user ? ToSummary(user) : null;

    public async Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default)
        => await userManager.FindByIdAsync(userId) is { } user && await userManager.IsInRoleAsync(user, role);

    // Compared with the app's clock, as the users list counts locked accounts.
    public async Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default)
        => await userManager.FindByIdAsync(userId) is { LockoutEnd: { } end } && end > clock.GetUtcNow();

    public async Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || user.EmailConfirmed)
            return null;

        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var result = await userManager.ConfirmEmailAsync(user, token);
        return result.Succeeded ? ToSummary(user) : throw new InvalidOperationException(Describe(result));
    }

    public async Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return null;

        // Idempotent: each step runs only when it is still needed, so a retry after a partly saved reset finishes it
        // (2FA already off, key still there) instead of answering "nothing to change".
        var disable = user.TwoFactorEnabled;
        var removeKey = await AuthenticatorKeys.ExistsAsync(userManager, user);
        if (!disable && !removeKey)
            return null;

        // Every step is checked (IdentityResults.Check). A refusal before anything was saved throws
        // IdentityChangeRefusedException (nothing to audit or cut); a refusal after a save throws
        // IdentityChangePartlySavedException, so the handler still audits and ends the sessions for what is in effect.
        var saved = new List<string>();
        try
        {
            if (disable)
            {
                IdentityResults.Check(await userManager.SetTwoFactorEnabledAsync(user, false));
                saved.Add("two-factor turned off");
                twoFactorStatus.Forget(user.Id);
            }
            if (removeKey)
            {
                await AuthenticatorKeys.RemoveAsync(userManager, user);
                saved.Add("authenticator key removed");
            }
            IdentityResults.Check(await userManager.UpdateSecurityStampAsync(user));
        }
        catch (IdentityChangeRefusedException refused) when (saved.Count > 0)
        {
            throw new IdentityChangePartlySavedException(ToSummary(user), string.Join(", ", saved), refused.Message);
        }
        return ToSummary(user);
    }

    public async Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return null;

        // Checked like the 2FA reset above: a lock refused before its end date was saved is never reported, audited or
        // followed by a session cutoff. Once the end date is saved the lock (or unlock) is in effect, so a later refused
        // step throws IdentityChangePartlySavedException and the handler still audits it and cuts the sessions. Every step
        // is safe to repeat, so a retry finishes the job.
        var saved = false;
        try
        {
            if (lockoutEndUtc.HasValue)
            {
                if (!user.LockoutEnabled)
                    IdentityResults.Check(await userManager.SetLockoutEnabledAsync(user, true));
                IdentityResults.Check(await userManager.SetLockoutEndDateAsync(user, lockoutEndUtc));
                saved = true;
                IdentityResults.Check(await userManager.UpdateSecurityStampAsync(user));   // invalidates the current cookies
            }
            else
            {
                IdentityResults.Check(await userManager.SetLockoutEndDateAsync(user, null));
                saved = true;
                IdentityResults.Check(await userManager.ResetAccessFailedCountAsync(user));
            }
        }
        catch (IdentityChangeRefusedException refused) when (saved)
        {
            throw new IdentityChangePartlySavedException(ToSummary(user),
                lockoutEndUtc.HasValue ? "lockout end date set" : "lockout end date cleared", refused.Message);
        }
        return ToSummary(user);
    }

    public async Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default)
    {
        var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return false;

        // The same context and the same transaction that erased the domain data (DeleteMyAccountCommandHandler).
        dbContext.UserRoles.RemoveRange(dbContext.UserRoles.Where(r => r.UserId == userId));
        dbContext.UserLogins.RemoveRange(dbContext.UserLogins.Where(l => l.UserId == userId));
        dbContext.UserTokens.RemoveRange(dbContext.UserTokens.Where(t => t.UserId == userId));   // the authenticator key and recovery codes
        dbContext.UserClaims.RemoveRange(dbContext.UserClaims.Where(c => c.UserId == userId));

        var placeholder = ErasedPerson.AccountEmail(userId);
        user.Email = placeholder;
        user.NormalizedEmail = placeholder.ToUpperInvariant();
        user.UserName = placeholder;
        user.NormalizedUserName = placeholder.ToUpperInvariant();
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.TwoFactorEnabled = false;
        user.FullNameEn = ErasedPerson.NameEn;
        user.FullNameAr = ErasedPerson.NameAr;
        user.DisplayName = string.Empty;
        user.PreferredLanguage = null;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        user.AccessFailedCount = 0;
        user.SecurityStamp = Guid.NewGuid().ToString("N");   // every existing sign-in cookie is dropped at the next validation
        user.ConcurrencyStamp = Guid.NewGuid().ToString("N");

        try
        {
            await dbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    public async Task<bool> DeleteAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return false;
        try
        {
            var result = await userManager.DeleteAsync(user);
            return result.Succeeded;
        }
        catch (DbUpdateException)
        {
            return false;   // records tied by a foreign key
        }
    }

    private static IdentityUserSummary ToSummary(ApplicationUser user)
        => new(user.Id, user.Email ?? user.UserName ?? user.Id, user.FullNameEn, user.FullNameAr);

    private static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Description));
}
