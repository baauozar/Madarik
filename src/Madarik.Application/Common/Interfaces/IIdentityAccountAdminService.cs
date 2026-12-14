namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Support operations on Identity accounts (confirm email, reset 2FA, lock, delete, list)
/// without exposing UserManager to the Application layer or the controllers. Business rules are in the handlers (UserAccountCommands).
/// </summary>
public interface IIdentityAccountAdminService
{
    /// <summary>A page of accounts (search by email and the two names) with site-wide counts: all accounts, locked ones, and admins.</summary>
    Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default);

    Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default);

    Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default);

    /// <summary>Whether the account is locked out now (its lockout end lies ahead); false for an unknown account.</summary>
    Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default);

    /// <summary>Returns null if the user does not exist or the email is already confirmed.</summary>
    Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Disables 2FA if it is enabled and deletes the key if one exists, then updates the SecurityStamp. null if the account does not exist or neither was needed.
    /// Idempotent: a retry after a partly saved reset finishes it.
    /// </summary>
    /// <exception cref="Exceptions.IdentityChangeRefusedException">Identity refused the first step: nothing was saved.</exception>
    /// <exception cref="Exceptions.IdentityChangePartlySavedException">A later step was refused after a save.</exception>
    Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default);

    /// <summary>Lock for a set period or unlock (resetting failed attempts). Safe to repeat.</summary>
    /// <exception cref="Exceptions.IdentityChangeRefusedException">Identity refused before the end date was saved.</exception>
    /// <exception cref="Exceptions.IdentityChangePartlySavedException">The end date was saved, a later step was refused.</exception>
    Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default);

    /// <summary>Permanent delete. false if the database refused because of related records.</summary>
    Task<bool> DeleteAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Account deletion by its owner: the Identity row stays (Enrollments and InstructorApplications reference it by foreign key) but is emptied:
    /// no email, name, phone or password, locked forever, with no roles, external logins or tokens. false if not found.
    /// </summary>
    Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default);
}

public sealed record AdminUsersPageDto(
    IReadOnlyList<AdminUserListItemDto> Items,
    int CurrentPage,
    int TotalPages,
    int MatchingAccounts,
    int TotalAccounts,
    int LockedAccounts,
    int AdminAccounts);

public sealed record AdminUserListItemDto(
    string Id,
    string FullNameEn,
    string FullNameAr,
    string Email,
    IReadOnlyList<string> Roles,
    bool IsLockedOut,
    int AccessFailedCount,
    DateTimeOffset? LockoutEnd,
    DateTime CreatedAtUtc,
    bool TwoFactorEnabled,
    bool EmailConfirmed)
{
    /// <summary>
    /// An admin or instructor without 2FA: the staff workspaces require it (StaffTwoFactorRule), so the users page warns
    /// about this account instead of showing the same neutral badge as a student without 2FA.
    /// </summary>
    public bool IsStaffWithoutTwoFactor => !TwoFactorEnabled &&
        Roles.Any(r => r is Madarik.Domain.Constants.AppRoles.Admin or Madarik.Domain.Constants.AppRoles.Instructor);
}
