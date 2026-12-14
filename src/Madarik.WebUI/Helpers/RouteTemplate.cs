using Microsoft.AspNetCore.Diagnostics;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// What logs name instead of the request path: the route template ("/verify/{certificateCode}/pdf"), so a value in
/// the address (a certificate code names a person) never reaches a log.
/// </summary>
public static class RouteTemplate
{
    public static string Of(Endpoint? endpoint) => (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";

    /// <summary>The exception handler clears the endpoint before its handlers run; its feature keeps the original one.</summary>
    public static string Of(HttpContext context)
        => Of(context.GetEndpoint() ?? context.Features.Get<IExceptionHandlerFeature>()?.Endpoint);
}
