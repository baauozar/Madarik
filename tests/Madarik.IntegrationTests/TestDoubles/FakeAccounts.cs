using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The account admin service without Identity: every account is found, locks and deletes succeed, and no account is an
/// admin. <paramref name="instructor"/> is whether an account holds the Instructor role and <paramref name="locked"/>
/// whether it is locked out (what Approve re-reads about a profile's owner). Listing, email confirmation, 2FA reset and
/// anonymising are not used by the tests that take it.
/// </summary>
public sealed class FakeAccounts(bool instructor = true, bool locked = false) : IIdentityAccountAdminService
{
    private static IdentityUserSummary Summary(string userId) => new(userId, $"{userId}@academy.test", "Lina", "لينا");

    public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
        => Task.FromResult<IdentityUserSummary?>(Summary(userId));

    public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default)
        => Task.FromResult(instructor && role == AppRoles.Instructor);

    public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => Task.FromResult(locked);

    public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default)
        => Task.FromResult<IdentityUserSummary?>(Summary(userId));

    public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => Task.FromResult(true);

    public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
}
