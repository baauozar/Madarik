using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Mediator;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// Manual cache clearing from the admin dashboard. The handler itself does nothing: after it succeeds, PublicCacheInvalidationBehavior clears the public pages,
/// the HybridCache data tagged "public" and the admin statistics on every server, like any command that changes what visitors see.
/// </summary>
public sealed record EvictPlatformCacheCommand : ICommand<bool>, IInvalidatesPublicCache;

public sealed class EvictPlatformCacheCommandHandler(ICurrentUser currentUser) : ICommandHandler<EvictPlatformCacheCommand, bool>
{
    public ValueTask<bool> Handle(EvictPlatformCacheCommand request, CancellationToken ct)
    {
        if (!currentUser.IsInRole(AppRoles.Admin))
            throw new UnauthorizedAccessException("Only administrators can clear the platform cache.");
        return ValueTask.FromResult(true);
    }
}
