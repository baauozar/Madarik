using Madarik.Application.Common.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

public sealed class UserDirectory(UserManager<ApplicationUser> userManager, TimeProvider clock) : IUserDirectory
{
    public async Task<string?> GetEmailAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return null;

        var user = await userManager.FindByIdAsync(userId);
        return user?.Email;
    }

    public async Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default)
    {
        var users = await userManager.GetUsersInRoleAsync(role);
        var now = clock.GetUtcNow();
        return users
            .Where(u => !string.IsNullOrWhiteSpace(u.Email) && (u.LockoutEnd == null || u.LockoutEnd < now))
            .Select(u => u.Email!)
            .Distinct()
            .ToList();
    }

    public async Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return (null, null);

        var user = await userManager.FindByIdAsync(userId);
        return user is null ? (null, null) : (user.FullNameEn, user.FullNameAr);
    }

    public async Task<IReadOnlyList<UserContact>> GetContactsAsync(IReadOnlyCollection<string> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return [];

        var ids = userIds.Distinct().ToList();
        var rows = await userManager.Users
            .Where(u => ids.Contains(u.Id) && u.Email != null)
            .Select(u => new { u.Id, u.Email, u.PreferredLanguage })
            .ToListAsync(ct);
        return rows
            .Select(r => new UserContact(r.Id, r.Email!, r.PreferredLanguage switch { "ar" => true, "en" => false, _ => null }))
            .ToList();
    }

    public async Task<IReadOnlyList<UserDisplayName>> GetDisplayNamesAsync(IReadOnlyCollection<string> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0)
            return [];

        return await userManager.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => new UserDisplayName(u.Id, u.FullNameEn, u.FullNameAr))
            .ToListAsync(ct);
    }

    public async Task<bool> IsAccountEmailAsync(string email, CancellationToken ct = default)
        => !string.IsNullOrWhiteSpace(email) && await userManager.FindByEmailAsync(email.Trim()) is not null;

    public async Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return null;

        var user = await userManager.FindByEmailAsync(email);
        return user?.PreferredLanguage switch
        {
            "ar" => true,
            "en" => false,
            _ => null
        };
    }
}
