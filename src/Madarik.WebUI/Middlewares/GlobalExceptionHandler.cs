using System.Globalization;
using Madarik.Application.Common.Exceptions;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Madarik.WebUI.Middlewares;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    ITempDataDictionaryFactory tempDataFactory) : IExceptionHandler
{
    /// <summary>Set on every response this handler answers (500 included), so a report can be matched to the log.</summary>
    public const string CorrelationHeader = "X-Correlation-Id";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (await TryHandleExpectedAsync(httpContext, exception, cancellationToken))
            return true;

        var correlationId = httpContext.TraceIdentifier;
        logger.LogError(exception, "Unhandled exception on {Route} [CorrelationId: {CorrelationId}]",
            RouteTemplate.Of(httpContext), correlationId);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        httpContext.Response.Headers[CorrelationHeader] = correlationId;

        if (IsAjaxOrApi(httpContext))
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
            };
            problem.Extensions["correlationId"] = correlationId;
            await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
            return true;
        }

        // A page request is not redirected: returning false lets UseExceptionHandler("/error") re-execute in place,
        // so the failing request keeps its 500 status and path, and the page shows this same TraceIdentifier.
        // (A 302 to /error/500 showed the id of the follow-up GET, which no log line with the exception carries.)
        return false;
    }

    /// <summary>
    /// Answers the exceptions that are part of the contract (validation 400, not found 404, business rule, AJAX
    /// concurrency 409) and returns false for a real failure. Development calls it directly
    /// (<see cref="ExpectedExceptionsInDevelopmentMiddleware"/>) so real failures still reach the developer page.
    /// </summary>
    public async ValueTask<bool> TryHandleExpectedAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        bool isAjaxOrApi = IsAjaxOrApi(httpContext);

        // A concurrency conflict outside AJAX is a real failure here (form posts are answered by ValidationExceptionFilter
        // before it gets this far): the 500 path handles it.
        if (exception is not (ValidationException or BusinessRuleException or NotFoundException
            or Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException) ||
            (exception is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException && !isAjaxOrApi))
            return false;

        var correlationId = httpContext.TraceIdentifier;
        httpContext.Response.Headers[CorrelationHeader] = correlationId;

        if (exception is ValidationException validationEx)
        {
            logger.LogWarning("Validation failure on {Route} [CorrelationId: {CorrelationId}]",
                RouteTemplate.Of(httpContext), correlationId);

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;

            var problem = new ValidationProblemDetails(validationEx.Errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more validation errors occurred.",
            };
            problem.Extensions["correlationId"] = correlationId;

            await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
            return true;
        }

        // A concurrent edit in an AJAX request: 409 with an understandable message instead of 500 (normal form requests are handled by ValidationExceptionFilter).
        if (exception is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            logger.LogWarning(exception, "Concurrent edit rejected on {Route} [CorrelationId: {CorrelationId}]",
                RouteTemplate.Of(httpContext), correlationId);
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await httpContext.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = HttpContextText.Text(httpContext, "Notice_ConcurrentEdit"),
                correlationId
            }, cancellationToken);
            return true;
        }

        if (exception is BusinessRuleException businessEx)
        {
            var isRtl = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
            var localizedMsg = isRtl ? businessEx.MessageAr : businessEx.MessageEn;

            if (isAjaxOrApi)
            {
                httpContext.Response.StatusCode = exception is PaymentRequiredException
                    ? StatusCodes.Status402PaymentRequired
                    : StatusCodes.Status400BadRequest;

                await httpContext.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    message = localizedMsg,
                    correlationId
                }, cancellationToken);
                return true;
            }

            var tempData = tempDataFactory.GetTempData(httpContext);
            // They used to be written as SuccessMessage, so the error message showed as a green success notice.
            MadarikControllerBase.SetNotice(tempData, localizedMsg, ToastKind.Error);
            tempData.Save();

            httpContext.Response.Redirect("/courses");
            return true;
        }

        // NotFoundException is all that is left.
        logger.LogInformation("Resource not found on {Route}: {Message} [CorrelationId: {CorrelationId}]",
            RouteTemplate.Of(httpContext), exception.Message, correlationId);

        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;

        if (isAjaxOrApi)
        {
            var notFound = new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "The requested resource was not found.",
            };
            notFound.Extensions["correlationId"] = correlationId;
            await httpContext.Response.WriteAsJsonAsync(notFound, cancellationToken);
            return true;
        }

        httpContext.Response.Redirect("/error/404");
        return true;
    }

    private static bool IsAjaxOrApi(HttpContext httpContext) =>
        httpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
        httpContext.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}
