// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;

namespace Madarik.Application.Features.Admin;

/// <summary>Support: the message did not arrive, or an internal/test account.</summary>
public sealed record ConfirmUserEmailCommand(string UserId) : ICommand<UserAccountResult>;

public sealed class ConfirmUserEmailCommandValidator : AbstractValidator<ConfirmUserEmailCommand>
{
    public ConfirmUserEmailCommandValidator() => RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
}

public sealed class ConfirmUserEmailCommandHandler(IIdentityAccountAdminService accounts, IActivityLogger activityLogger)
    : ICommandHandler<ConfirmUserEmailCommand, UserAccountResult>
{
    public async ValueTask<UserAccountResult> Handle(ConfirmUserEmailCommand request, CancellationToken ct)
    {
        var user = await accounts.ConfirmEmailAsync(request.UserId, ct);
        if (user is null)
            return UserAccountResult.Of(UserAccountOutcome.NothingToChange);

        await activityLogger.LogAsync("ConfirmEmailManually", "User", user.UserId, $"Admin confirmed email for {user.Email}", ct);
        return UserAccountResult.Of(UserAccountOutcome.Done, user.Email);
    }
}

// ═══════════ Reset two-factor authentication ═══════════
