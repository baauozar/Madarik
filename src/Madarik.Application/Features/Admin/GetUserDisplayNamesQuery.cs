using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;

namespace Madarik.Application.Features.Admin;

/// <summary>The account names of the people on an admin page (signed-in sessions), so the page names the person.</summary>
public sealed record GetUserDisplayNamesQuery(IReadOnlyCollection<string> UserIds) : IQuery<IReadOnlyList<UserDisplayName>>;

public sealed class GetUserDisplayNamesQueryValidator : AbstractValidator<GetUserDisplayNamesQuery>
{
    public const int MaxIds = 1000;

    public GetUserDisplayNamesQueryValidator()
        => RuleFor(x => x.UserIds).NotNull().Must(ids => ids is null || ids.Count <= MaxIds);
}

public sealed class GetUserDisplayNamesQueryHandler(IUserDirectory users)
    : IQueryHandler<GetUserDisplayNamesQuery, IReadOnlyList<UserDisplayName>>
{
    public async ValueTask<IReadOnlyList<UserDisplayName>> Handle(GetUserDisplayNamesQuery request, CancellationToken ct) =>
        await users.GetDisplayNamesAsync(request.UserIds, ct);
}
