using Microsoft.AspNetCore.SignalR;

namespace Madarik.WebUI.Filters;

/// <summary>
/// The connection itself is refused at negotiate by the HubAccess policy (<see cref="HubAccessHandler"/>). This filter
/// covers an already open connection whose account loses 2FA: every hub call fails with <see cref="RequiredCode"/>,
/// which the browser recognises and stops on instead of retrying. The gate asks the account, never the amr=mfa claim the
/// connection was opened with, and turning 2FA off also ends the account's open connections.
/// </summary>
public sealed class StaffTwoFactorHubFilter : IHubFilter
{
    /// <summary>Stable error code sent to the client (HubException messages reach it even without detailed errors).</summary>
    public const string RequiredCode = "staff-2fa-required";

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var gate = invocationContext.ServiceProvider.GetRequiredService<StaffTwoFactorGate>();
        if (await gate.MustTurnItOnAsync(invocationContext.Context.User))
            throw new HubException(RequiredCode);

        return await next(invocationContext);
    }
}
