// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// Allowed only for an account with no orders, enrollments or taught courses, that is not an admin and not your own.
/// Accounts with a financial/academic record are locked instead of deleted, to keep invoices and certificates.
/// </summary>
public sealed record DeleteUserAccountCommand(string UserId) : ICommand<UserAccountResult>, IInvalidatesPublicCache;

public sealed class DeleteUserAccountCommandValidator : AbstractValidator<DeleteUserAccountCommand>
{
    public DeleteUserAccountCommandValidator() => RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
}

public sealed class DeleteUserAccountCommandHandler(
    IIdentityAccountAdminService accounts,
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    IActivityLogger activityLogger,
    TimeProvider clock) : ICommandHandler<DeleteUserAccountCommand, UserAccountResult>
{
    public async ValueTask<UserAccountResult> Handle(DeleteUserAccountCommand request, CancellationToken ct)
    {
        var user = await accounts.FindAsync(request.UserId, ct);
        if (user is null)
            return UserAccountResult.Of(UserAccountOutcome.NotFound);

        if (string.Equals(user.UserId, currentUser.UserId, StringComparison.Ordinal) ||
            await accounts.IsInRoleAsync(user.UserId, AppRoles.Admin, ct))
            return UserAccountResult.Of(UserAccountOutcome.ProtectedAccount, user.Email);

        var hasHistory =
            await dbContext.Orders.IgnoreQueryFilters().AnyAsync(o => o.StudentUserId == user.UserId, ct) ||
            await dbContext.Enrollments.IgnoreQueryFilters().AnyAsync(e => e.StudentUserId == user.UserId, ct) ||
            await dbContext.Courses.IgnoreQueryFilters().AnyAsync(c => c.InstructorProfile != null && c.InstructorProfile.ApplicationUserId == user.UserId, ct);
        if (hasHistory)
            return UserAccountResult.Of(UserAccountOutcome.HasHistory, user.Email);

        // The empty instructor profile (it has no courses, checked above) is tied to the account by a Restrict key, so it must be deleted for real first
        // (ExecuteDelete deliberately bypasses the soft-delete interception). Both steps are in one transaction: if Identity refuses the delete
        // (a previous teaching application, for example) the profile comes back as it was, instead of being lost while the account remains.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        var deleted = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);

            // The profile's change requests first (Restrict key on the profile), matched by the account's profile ids.
            var profileIds = dbContext.InstructorProfiles.IgnoreQueryFilters()
                .Where(p => p.ApplicationUserId == user.UserId)
                .Select(p => p.Id);
            await dbContext.InstructorProfileChangeRequests.IgnoreQueryFilters()
                .Where(r => profileIds.Contains(r.InstructorProfileId))
                .ExecuteDeleteAsync(ct);
            await dbContext.InstructorProfiles.IgnoreQueryFilters()
                .Where(p => p.ApplicationUserId == user.UserId)
                .ExecuteDeleteAsync(ct);

            if (!await accounts.DeleteAsync(user.UserId, ct))
                return false;   // the transaction is rolled back by leaving without a commit

            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return true;
        });
        if (!deleted)
            return UserAccountResult.Of(UserAccountOutcome.Blocked, user.Email);

        // Deleted: the rest must run even if the admin's request is cancelled now.
        sessions.EndSessionsStartedBefore(user.UserId, clock.GetUtcNow(), SessionEndReason.Deleted);
        await liveSessions.EndLiveSessionsAsync(user.UserId, CancellationToken.None);
        await activityLogger.LogAsync("DeleteUser", "User", user.UserId, $"Deleted account {user.Email}", CancellationToken.None);
        return UserAccountResult.Of(UserAccountOutcome.Done, user.Email);
    }
}
