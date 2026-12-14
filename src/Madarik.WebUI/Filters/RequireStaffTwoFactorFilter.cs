using Madarik.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// Enforces two-factor authentication on admin and instructor accounts inside the two workspaces (the Admin and Instructor areas) only.
/// It is not enforced on public pages (including /instructors) or the Student area: the area comes from route data, not from the start of the URL.
/// Outside the two areas: every action that carries <see cref="RequiresStaffTwoFactorAttribute"/> (such as /healthz).
/// </summary>
public sealed class RequireStaffTwoFactorFilter(
    UserManager<ApplicationUser> userManager,
    IConfiguration configuration,
    Microsoft.AspNetCore.Hosting.IWebHostEnvironment environment,
    TwoFactorStatusCache twoFactorStatus) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (StaffTwoFactorRule.IsEnforced(configuration, environment) &&
            (StaffTwoFactorRule.IsStaffArea(context.RouteData.Values["area"] as string) || IsMarked(context)) &&
            await StaffTwoFactorRule.MustTurnItOnAsync(context.HttpContext.User, userManager, twoFactorStatus, trustSignInClaim: true))
        {
            // The security page is available to every role (the student page used to give 403 to an instructor who is not a student)
            context.Result = new RedirectResult("/account/security?required=true");
            return;
        }

        await next();
    }

    /// <summary>The attribute on the action or its controller (endpoint metadata holds both).</summary>
    private static bool IsMarked(ActionExecutingContext context)
        => context.ActionDescriptor.EndpointMetadata.OfType<RequiresStaffTwoFactorAttribute>().Any();
}
