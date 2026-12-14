namespace Madarik.Application.Common.Interfaces;

/// <summary>Role operations on Identity accounts without exposing UserManager to the Application layer.</summary>
public interface IIdentityRoleService
{
    Task PromoteToInstructorAsync(string userId, CancellationToken ct = default);

    /// <summary>Whether the account exists and its address was confirmed (false for an unknown account).</summary>
    Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Adds the role and updates the SecurityStamp (the cookie refreshes automatically). Returns the user's email, or null if the user was not found or already has it.
    /// Throws when Identity refuses the change.
    /// </summary>
    Task<IdentityUserSummary?> AddToRoleAsync(string userId, string role, CancellationToken ct = default);

    /// <summary>Removes the role and updates the SecurityStamp. Returns null if the user was not found or did not have it. Throws when Identity refuses.</summary>
    Task<IdentityUserSummary?> RemoveFromRoleAsync(string userId, string role, CancellationToken ct = default);

    /// <summary>
    /// How many accounts that are not locked out hold the role now, leaving out <paramref name="exceptUserId"/>
    /// (the last usable admin can never be demoted: a locked admin cannot sign in to fix anything).
    /// </summary>
    Task<int> CountUnlockedInRoleAsync(string role, string? exceptUserId = null, CancellationToken ct = default);
}

public sealed record IdentityUserSummary(string UserId, string Email, string FullNameEn, string FullNameAr);
