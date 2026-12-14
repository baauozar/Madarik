// Grant/revoke roles from the users screen. The logic (creating the instructor profile + the log) used to be inside UsersController.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record AssignUserRoleCommand(string UserId, string RoleName) : ICommand<string?>;

public sealed record RemoveUserRoleCommand(string UserId, string RoleName) : ICommand<string?>;

internal static class ManageableRoles
{
    public static readonly string[] All = [AppRoles.Admin, AppRoles.Instructor, AppRoles.Student];
}

public sealed class AssignUserRoleCommandValidator : AbstractValidator<AssignUserRoleCommand>
{
    public AssignUserRoleCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.RoleName).Must(r => ManageableRoles.All.Contains(r)).WithText("Val_UnknownRole", "Unknown role.");
    }
}

public sealed class RemoveUserRoleCommandValidator : AbstractValidator<RemoveUserRoleCommand>
{
    public RemoveUserRoleCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.RoleName).Must(r => ManageableRoles.All.Contains(r)).WithText("Val_UnknownRole", "Unknown role.");
    }
}

public sealed class AssignUserRoleCommandHandler(
    IAppDbContext dbContext,
    IIdentityRoleService identityRoles,
    IActivityLogger activityLogger) : ICommandHandler<AssignUserRoleCommand, string?>
{
    /// <returns>The user's email on success, or null if not found or they already have the role.</returns>
    public async ValueTask<string?> Handle(AssignUserRoleCommand request, CancellationToken ct)
    {
        // Identity saves the role on the same context: the role, the instructor profile and the audit row commit together,
        // so a failed save no longer leaves an instructor without a profile (who could not create a course).
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);
            var email = await AssignAsync(request, ct);
            if (email is not null && transaction is not null)
                await transaction.CommitAsync(ct);
            return email;
        });
    }

    private async Task<string?> AssignAsync(AssignUserRoleCommand request, CancellationToken ct)
    {
        var user = await identityRoles.AddToRoleAsync(request.UserId, request.RoleName, ct);
        if (user is null)
            return null;

        // The instructor needs an InstructorProfile tied to their account for the instructor studio to work
        if (request.RoleName == AppRoles.Instructor &&
            !await dbContext.InstructorProfiles.AnyAsync(i => i.ApplicationUserId == user.UserId, ct))
        {
            // The public name: the account's name in that language, else in the other one, else the neutral default.
            // Never the email (nor anything that looks like one): it would be published on the instructors page.
            var nameEn = PublicName(user.FullNameEn);
            var nameAr = PublicName(user.FullNameAr);
            await dbContext.InstructorProfiles.AddAsync(new InstructorProfile(
                nameEn ?? nameAr ?? InstructorProfileDefaults.NameEn,
                nameAr ?? nameEn ?? InstructorProfileDefaults.NameAr,
                InstructorProfileDefaults.TitleEn,
                InstructorProfileDefaults.TitleAr,
                InstructorProfileDefaults.BioEn,
                InstructorProfileDefaults.BioAr,
                InstructorProfileDefaults.BioEn,
                InstructorProfileDefaults.BioAr,
                photoUrl: null,
                user.UserId), ct);
        }

        await activityLogger.StageAsync("AssignRole", "ApplicationUser", user.UserId, $"Granted role '{request.RoleName}' to {user.Email}", ct);
        await dbContext.SaveChangesAsync(ct);
        return user.Email;
    }

    private static string? PublicName(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Contains('@', StringComparison.Ordinal)
            ? null
            : trimmed[..Math.Min(trimmed.Length, InstructorProfileLimits.FullNameMax)];
    }
}

/// <remarks>
/// The target is resolved first and the resolved id compared: Identity finds "ADMIN-1" for "admin-1", so comparing the
/// id as typed let an admin remove their own Admin role by changing its letter case. The last admin that is not locked
/// out can never be demoted; if two admins demote each other at the same moment, the one that would leave none puts the
/// role back.
/// </remarks>
public sealed class RemoveUserRoleCommandHandler(
    ICurrentUser currentUser,
    IIdentityAccountAdminService accounts,
    IIdentityRoleService identityRoles,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    IActivityLogger activityLogger,
    TimeProvider clock,
    IAppDbContext dbContext) : ICommandHandler<RemoveUserRoleCommand, string?>
{
    public async ValueTask<string?> Handle(RemoveUserRoleCommand request, CancellationToken ct)
    {
        var target = await accounts.FindAsync(request.UserId, ct);
        if (target is null)
            return null;

        var removingAdmin = request.RoleName == AppRoles.Admin;

        // Protection: an admin cannot remove their own admin role (so the platform is not locked out)
        if (removingAdmin && string.Equals(target.UserId, currentUser.UserId, StringComparison.Ordinal))
            throw new BusinessRuleException("You cannot remove your own Admin role.", "لا يمكنك سحب دور المدير من حسابك.");

        if (removingAdmin && await accounts.IsInRoleAsync(target.UserId, AppRoles.Admin, ct) &&
            await identityRoles.CountUnlockedInRoleAsync(AppRoles.Admin, exceptUserId: target.UserId, ct) == 0)
            throw LastAdmin();

        var user = await identityRoles.RemoveFromRoleAsync(target.UserId, request.RoleName, ct);
        if (user is null)
            return null;

        // The rollback throws if Identity refuses it (IdentityRoleService checks the result): never a silent "done".
        if (removingAdmin && await identityRoles.CountUnlockedInRoleAsync(AppRoles.Admin, ct: CancellationToken.None) == 0)
        {
            // Put the role back before refusing (best effort: LastAdmin is thrown either way).
            _ = await identityRoles.AddToRoleAsync(user.UserId, AppRoles.Admin, CancellationToken.None);
            throw LastAdmin();
        }

        // The cookie and the open WebSocket carry the old role: they end now instead of waiting for the SecurityStamp check.
        // Signing in again after that starts a new session with the current roles.
        // Saved: the rest must run even if the admin's request is cancelled now.
        sessions.EndSessionsStartedBefore(user.UserId, clock.GetUtcNow(), SessionEndReason.RolesChanged);
        await liveSessions.EndLiveSessionsAsync(user.UserId, CancellationToken.None);

        // A former instructor's proposal must not go live on a later approval.
        if (request.RoleName == AppRoles.Instructor)
            await dbContext.WithdrawPendingProfileChangeAsync(user.UserId, CancellationToken.None);

        await activityLogger.LogAsync("RemoveRole", "ApplicationUser", user.UserId, $"Removed role '{request.RoleName}' from {user.Email}", CancellationToken.None);
        return user.Email;
    }

    private static BusinessRuleException LastAdmin()
        => new("The last admin account cannot lose the Admin role. Grant it to someone else first.",
            "لا يمكن سحب دور المدير من آخر حساب مدير. امنحه لحساب آخر أولاً.");
}
