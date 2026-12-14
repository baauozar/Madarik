using Microsoft.AspNetCore.Authorization;

namespace Madarik.WebUI.Filters;

/// <summary>The staff 2FA part of <see cref="Domain.Constants.AppPolicies.HubAccess"/>.</summary>
public sealed class HubAccessRequirement : IAuthorizationRequirement;

/// <summary>
/// Refuses a staff account without 2FA at negotiate (403). Before this the connection opened and the hub filter
/// aborted it at once, and the browser reconnected forever.
/// </summary>
public sealed class HubAccessHandler(StaffTwoFactorGate gate) : AuthorizationHandler<HubAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, HubAccessRequirement requirement)
    {
        if (!await gate.MustTurnItOnAsync(context.User))
            context.Succeed(requirement);
    }
}
