using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The role service without Identity. <paramref name="refusePromotion"/> makes the instructor grant fail as Identity would;
/// <paramref name="roleHolderFound"/> makes a role removal find the account; <paramref name="unlockedInRole"/> is what the
/// last-admin guard counts; <paramref name="emailConfirmed"/> is every account's confirmation. Promotions counts the
/// grants that went through.
/// </summary>
public sealed class FakeRoles(bool refusePromotion = false, bool roleHolderFound = false, int unlockedInRole = 1, bool emailConfirmed = true) : IIdentityRoleService
{
    public int Promotions { get; private set; }

    public Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default) => Task.FromResult(emailConfirmed);

    public Task PromoteToInstructorAsync(string userId, CancellationToken ct = default)
    {
        if (refusePromotion)
            throw new IdentityChangeRefusedException("Identity refused the role.");
        Promotions++;
        return Task.CompletedTask;
    }

    public Task<IdentityUserSummary?> AddToRoleAsync(string userId, string role, CancellationToken ct = default)
        => Task.FromResult<IdentityUserSummary?>(null);

    public Task<IdentityUserSummary?> RemoveFromRoleAsync(string userId, string role, CancellationToken ct = default)
        => Task.FromResult(roleHolderFound ? new IdentityUserSummary(userId, $"{userId}@test.local", "Role holder", "صاحب الدور") : null);

    public Task<int> CountUnlockedInRoleAsync(string role, string? exceptUserId = null, CancellationToken ct = default)
        => Task.FromResult(unlockedInRole);
}
