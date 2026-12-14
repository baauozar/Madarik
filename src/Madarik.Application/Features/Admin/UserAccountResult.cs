// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using Madarik.Application.Common.Caching;

namespace Madarik.Application.Features.Admin;

public enum UserAccountOutcome
{
    Done,
    NotFound,
    NothingToChange,
    ProtectedAccount,   // your own account (or an admin account when deleting)
    /// <summary>Another admin: locking or resetting 2FA needs the Admin role removed first.</summary>
    AdminAccount,
    HasHistory,         // orders/enrollments/courses: lock instead of delete
    Blocked,            // the database refused (related records)
    /// <summary>Identity refused to save the change (another admin changed the account a moment ago): nothing was done.</summary>
    NotSaved
}

public sealed record UserAccountResult(UserAccountOutcome Outcome, string? Email = null) : ICommandOutcome
{
    public bool Changed => Outcome == UserAccountOutcome.Done;

    public static UserAccountResult Of(UserAccountOutcome outcome, string? email = null) => new(outcome, email);
}

// ═══════════ Manual email confirmation ═══════════
