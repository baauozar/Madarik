using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Microsoft.AspNetCore.SignalR;

namespace Madarik.Infrastructure.Realtime;

/// <summary>
/// One rule for all hubs: a connection whose session started before the time its owner's sessions were ended (lock, deletion, role removal) does not open a connection
/// and calls no method, and it is cut at once. Signing in again afterwards starts a new session, which passes.
/// Every open connection is kept in <see cref="HubSessionRegistry"/>, so a cutoff that arrives later aborts it from the
/// server side even if the client never calls a method (the notifications hub has none).
/// </summary>
public sealed class RevokedUserHubFilter(IActiveUserSessionTracker sessions, HubSessionRegistry hubs) : IHubFilter
{
    public ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (IsEnded(invocationContext.Context))
        {
            invocationContext.Context.Abort();
            return ValueTask.FromResult<object?>(null);
        }

        return next(invocationContext);
    }

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        // Registered before the check: a cutoff applied in between either is seen here or finds the connection to abort.
        hubs.Add(context.Context);
        if (IsEnded(context.Context))
        {
            hubs.Remove(context.Context);
            context.Context.Abort();
            return;
        }

        try
        {
            await next(context);
        }
        catch
        {
            // SignalR does not call OnDisconnectedAsync when OnConnectedAsync fails.
            hubs.Remove(context.Context);
            throw;
        }
    }

    public async Task OnDisconnectedAsync(
        HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        hubs.Remove(context.Context);
        await next(context, exception);
    }

    // The kept session of "end my other sessions" gets no exemption here: it is keyed on a cookie value, and a copy of
    // that cookie would otherwise hold a live connection for hours. Its own page reconnects with the new cookie.
    private bool IsEnded(HubCallerContext context)
        => string.IsNullOrWhiteSpace(context.UserIdentifier) ||
           SessionStartClaim.EndedBy(context.UserIdentifier, context.User, sessions, ignoringKeep: true) is not null;
}
