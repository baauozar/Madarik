// Managing user accounts from the admin screen: list, confirm email, reset 2FA, lock, delete.
// The rules are here, and the implementation (UserManager) is behind IIdentityAccountAdminService.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Mediator;

namespace Madarik.Application.Features.Admin;

/// <summary>A page of accounts: the screen used to show all accounts at once, with up to seven forms per row.</summary>
public sealed record GetAdminUsersQuery(string? Search = null, int Page = 1, int PageSize = 25) : IQuery<AdminUsersPageDto>;

public sealed class GetAdminUsersQueryHandler(IIdentityAccountAdminService accounts)
    : IQueryHandler<GetAdminUsersQuery, AdminUsersPageDto>
{
    public async ValueTask<AdminUsersPageDto> Handle(GetAdminUsersQuery request, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(request.Page, request.PageSize);
        return await accounts.ListUsersAsync(request.Search?.Trim(), page, size, ct);
    }
}

public sealed class GetAdminUsersQueryValidator : AbstractValidator<GetAdminUsersQuery>
{
    public GetAdminUsersQueryValidator() => RuleFor(x => x.Search).MaximumLength(256);
}

// ═══════════ Unified results for the controller ═══════════
