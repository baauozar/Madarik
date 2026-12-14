using System.Collections;
using System.Globalization;
using Madarik.Application.Common.Exceptions;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Madarik.WebUI.Filters;

/// <summary>
/// Turns validation and business-rule exceptions into friendly MVC results.
/// Rules:
///  - A view is re-rendered ONLY for a POST that carried a real view model and only if that view exists.
///  - A GET never re-renders a view: it logs the errors and returns 400 (with the errors visible in Development).
///  - A POST without a view model (small buttons/forms) redirects back with a friendly message.
/// </summary>
public sealed class ValidationExceptionFilter(
    IModelMetadataProvider modelMetadataProvider,
    ITempDataDictionaryFactory tempDataFactory,
    ICompositeViewEngine viewEngine,
    IHostEnvironment environment,
    ILogger<ValidationExceptionFilter> logger) : IActionFilter
{
    private const string PostedModelKey = "Madarik.PostedViewModel";

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var model = context.ActionArguments.Values.FirstOrDefault(IsViewModelCandidate);
        if (model is not null)
        {
            context.HttpContext.Items[PostedModelKey] = model;
        }
    }

    // Only a real posted view model counts. Never: numbers, Guid, enums, CancellationToken (all value types),
    // strings, uploaded files, dictionaries, lists, or arrays.
    private static bool IsViewModelCandidate(object? value)
    {
        if (value is null) return false;
        if (value.GetType().IsValueType) return false;
        if (value is string or IFormFile or IFormFileCollection) return false;
        if (value is IEnumerable) return false;
        return true;
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
        if (context.Exception is null || context.ExceptionHandled)
            return;

        // GlobalExceptionHandler serializes ProblemDetails JSON for AJAX/API requests.
        if (IsAjaxOrApi(context.HttpContext.Request))
            return;

        var result = context.Exception switch
        {
            ValidationException refused => ValidationFailed(context, refused),
            // Before the business-rule case, so it works whether or not PaymentRequiredException derives from it.
            PaymentRequiredException payment => ToCheckout(context.HttpContext, payment),
            _ when IsWrite(context.HttpContext.Request) && WriteRefusal(context) is { } refusal => refusal,
            BusinessRuleException rule => BackWithNotice(context.HttpContext, IsRtl ? rule.MessageAr : rule.MessageEn, ToastKind.Error),
            _ => null
        };

        if (result is null)
            return;
        context.Result = result;
        context.ExceptionHandled = true;
    }

    private static bool IsAjaxOrApi(HttpRequest request)
        => request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
           request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    private static bool IsWrite(HttpRequest request) => !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);

    private static bool IsRtl => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>
    /// A GET answers 400 (the errors are shown in Development only); a POST with a view model re-renders its view when
    /// the view takes that model; any other POST goes back with the messages as a notice.
    /// </summary>
    private IActionResult ValidationFailed(ActionExecutedContext context, ValidationException refused)
    {
        var http = context.HttpContext;
        var errors = refused.Errors
            .SelectMany(group => group.Value.Select(message => (Field: group.Key, Message: message)))
            .ToList();

        var routeValues = context.RouteData.Values;
        logger.LogWarning(
            "Validation failed in {Controller}.{Action} ({Method}): {Errors}",
            routeValues["controller"],
            routeValues["action"],
            LogValues.Method(http.Request),
            string.Join(" | ", errors.Select(e => $"{e.Field}: {e.Message}")));

        foreach (var error in errors)
            context.ModelState.AddModelError(error.Field, error.Message);

        if (!IsWrite(http.Request))
            return ReadRefused(errors.Select(e => $"- {e.Field}: {e.Message}"));

        http.Items.TryGetValue(PostedModelKey, out var postedModel);
        var actionName = routeValues["action"]?.ToString() ?? "Index";
        var viewName = actionName is "Create" or "Edit" or "Login" or "Register" or "ResetPassword" or "ForgotPassword"
            ? actionName
            : "Index";

        if (postedModel is not null && ViewAccepts(context, viewName, postedModel))
        {
            return new ViewResult
            {
                ViewName = viewName,
                ViewData = new ViewDataDictionary(modelMetadataProvider, context.ModelState) { Model = postedModel },
                TempData = tempDataFactory.GetTempData(http),
                StatusCode = StatusCodes.Status400BadRequest
            };
        }

        // POST without a view model (buttons, small forms): go back with a friendly message.
        return BackWithNotice(http, string.Join(" ", errors.Select(e => e.Message).Distinct().Take(3)), ToastKind.Warning);
    }

    private IActionResult ReadRefused(System.Collections.Generic.IEnumerable<string> lines)
        => environment.IsDevelopment()
            ? new ContentResult
            {
                StatusCode = StatusCodes.Status400BadRequest,
                ContentType = "text/plain; charset=utf-8",
                Content = "Validation failed (shown only in Development):\n" + string.Join("\n", lines)
            }
            : new StatusCodeResult(StatusCodes.Status400BadRequest);

    /// <summary>A paid course was requested without a paid order: the checkout page of THAT course.</summary>
    private LocalRedirectResult ToCheckout(HttpContext http, PaymentRequiredException payment)
    {
        MadarikControllerBase.SetNotice(tempDataFactory.GetTempData(http), IsRtl ? payment.MessageAr : payment.MessageEn, ToastKind.Warning);
        return new LocalRedirectResult($"/checkout/{payment.CourseId}");
    }

    /// <summary>
    /// A POST refused on the way (no permission, item gone, Identity refused the change, someone else saved first): back
    /// to the page with a clear notice instead of a 500. Nothing from this request was saved.
    /// </summary>
    private IActionResult? WriteRefusal(ActionExecutedContext context)
    {
        var http = context.HttpContext;
        var exception = context.Exception!;
        switch (exception)
        {
            case UnauthorizedAccessException or NotFoundException:
                logger.LogWarning(exception, "Write action rejected in {Route}", RouteTemplate.Of(http));
                return BackWithNotice(http, http.Text(exception is NotFoundException ? "Notice_ItemNotFound" : "Notice_NoPermission"), ToastKind.Error);
            case IdentityChangeRefusedException:
                logger.LogWarning(exception, "Account change refused in {Route}", RouteTemplate.Of(http));
                return BackWithNotice(http, http.Text("Notice_AccountChangeRefused"), ToastKind.Error);
            // Two people edited the same item at once (RowVersion changed), or it was deleted during the edit: the latest version is loaded.
            case Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException:
                logger.LogWarning(exception, "Concurrent edit rejected in {Route}", RouteTemplate.Of(http));
                return BackWithNotice(http, http.Text("Notice_ConcurrentEdit"), ToastKind.Warning);
            default:
                return null;
        }
    }

    private IActionResult BackWithNotice(HttpContext http, string message, ToastKind kind)
    {
        MadarikControllerBase.SetNotice(tempDataFactory.GetTempData(http), message, kind);
        return RedirectBack(http);
    }

    /// <summary>
    /// The view exists and its @model takes the posted model. A dialog action (Create on a list page) posts a small
    /// form model while its Index view takes the list: rendering it would throw, turning a validation message into a 500.
    /// </summary>
    private bool ViewAccepts(ActionExecutedContext context, string viewName, object postedModel)
    {
        var found = viewEngine.FindView(context, viewName, isMainPage: true);
        if (!found.Success)
            return false;
        if (found.View is not RazorView razorView)
            return true;
        for (var type = razorView.RazorPage.GetType(); type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(RazorPage<>))
                return type.GetGenericArguments()[0].IsInstanceOfType(postedModel);
        }
        return true;
    }

    // Only same-host referers are used, and only their path and query (never an external redirect).
    private static IActionResult RedirectBack(HttpContext http)
    {
        // LocalRedirectResult used to throw an exception (a 500 error) for a path like "//evil.com" coming from the Referer.
        var back = SafeReferer.LocalPathOrNull(http.Request);
        return back is not null
            ? new LocalRedirectResult(back)
            : new RedirectToActionResult("Index", "Home", new { area = "" });
    }
}
