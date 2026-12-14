using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Madarik.WebUI.Extensions;

public static class HubAuthenticationResponseExtensions
{
    /// <summary>
    /// Hub requests get a plain 401/403 instead of a redirect to the login or error page, so the browser client stops on
    /// the status code instead of following a redirect to an HTML page. Every other request keeps the redirects.
    /// </summary>
    public static IServiceCollection AddBareHubAuthenticationResponses(this IServiceCollection services)
        => services.ConfigureApplicationCookie(o =>
        {
            var toLogin = o.Events.OnRedirectToLogin;
            var toAccessDenied = o.Events.OnRedirectToAccessDenied;
            o.Events.OnRedirectToLogin = c => HubStatus(c, StatusCodes.Status401Unauthorized) ?? toLogin(c);
            o.Events.OnRedirectToAccessDenied = c => HubStatus(c, StatusCodes.Status403Forbidden) ?? toAccessDenied(c);
        });

    private static Task? HubStatus(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        if (!HubStatusCodesMiddleware.IsHubRequest(context.Request.Path))
            return null;
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }
}
