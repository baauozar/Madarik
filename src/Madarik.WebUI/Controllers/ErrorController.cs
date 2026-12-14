using System.Security.Claims;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Controllers;

public sealed record CustomErrorPageViewModel(
    int StatusCode,
    string RequestId,
    string OriginalPath);

[AllowAnonymous]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ErrorController(ILogger<ErrorController> logger) : MadarikControllerBase
{
    /// <summary>
    /// Re-executed by UseExceptionHandler after GlobalExceptionHandler logged the failure: same request, same
    /// TraceIdentifier, so the id on the page is the one in the log. Nothing is logged twice here.
    /// </summary>
    [Route("/error")]
    [Route("/Home/Error")]
    public IActionResult HandleException()
    {
        var exceptionFeature = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        var originalPath = exceptionFeature?.Path ?? HttpContext.Request.Path.Value ?? "/";
        return ErrorPage(StatusCodes.Status500InternalServerError, originalPath);
    }

    [Route("/error/{statusCode:int:range(400,599)}")]
    public IActionResult HandleStatusCode(int statusCode)
    {
        var reExecuteFeature = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var originalPath = reExecuteFeature?.OriginalPath ?? HttpContext.Request.Path.Value ?? "/";

        // The user id, not the email, and the route template, not the path: ordinary logs keep no personal data
        // (a 504 on /verify/{certificateCode}/pdf would otherwise log the code).
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous";
        var route = RouteTemplate.Of(reExecuteFeature?.Endpoint);
        if (statusCode >= 500)
            logger.LogError("HTTP {StatusCode} returned. RequestId: {RequestId} | Route: {Route} | UserId: {UserId}",
                statusCode, HttpContext.TraceIdentifier, route, userId);
        else if (statusCode is 404 or 403)
            logger.LogWarning("HTTP {StatusCode} triggered. RequestId: {RequestId} | Route: {Route} | UserId: {UserId}",
                statusCode, HttpContext.TraceIdentifier, route, userId);

        return ErrorPage(statusCode, originalPath);
    }

    private ViewResult ErrorPage(int statusCode, string originalPath)
    {
        // TraceIdentifier is what GlobalExceptionHandler logs and sends as X-Correlation-Id; the re-execution cleared
        // the response headers, so the header is set again here.
        var correlationId = HttpContext.TraceIdentifier;
        Response.Headers[GlobalExceptionHandler.CorrelationHeader] = correlationId;
        Response.StatusCode = statusCode;
        return View("~/Views/Shared/Error.cshtml", new CustomErrorPageViewModel(statusCode, correlationId, originalPath));
    }
}
