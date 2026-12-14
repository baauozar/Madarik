using Madarik.Application.Common.Interfaces;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Filters;

/// <summary>
/// The post needs a passed human check before the action runs. It runs after antiforgery
/// validation (an authorization filter) and, being ordered after it, inside <see cref="UniformResponseTimeAttribute"/>, so
/// a refusal takes the same time as any other answer. A refusal sends no command: it re-renders <see cref="View"/> with
/// the action's model and a localized message, or, for a form that lives on another page, redirects to
/// <see cref="RedirectTo"/> with a notice. <see cref="Optional"/> only marks the endpoint: the sign-in post decides itself,
/// from its counters, whether a check is needed (<see cref="SignInHumanCheck"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireHumanCheckAttribute(string action, string? view = null) : Attribute, IAsyncActionFilter, IOrderedFilter, IHumanCheckEndpoint
{
    /// <summary>After <see cref="UniformResponseTimeAttribute"/> (order 0), so inside its floor.</summary>
    public const int FilterOrder = 1;

    public string Action { get; } = action;

    public string? View { get; } = view;

    /// <summary>Where a refused post goes back to when its form sits on another page (resend confirmation, on sign-in).</summary>
    public string? RedirectTo { get; set; }

    /// <summary>The action decides whether a check is needed and checks it itself.</summary>
    public bool Optional { get; set; }

    public int Order => FilterOrder;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (Optional)
        {
            await next();
            return;
        }

        var http = context.HttpContext;
        var outcome = await http.RequestServices.GetRequiredService<HumanCheckGate>().CheckAsync(http, Action, http.RequestAborted);
        if (outcome == HumanCheckOutcome.Passed)
        {
            await next();
            return;
        }

        context.Result = Refusal(context, MessageFor(http, outcome));
    }

    public static string MessageFor(HttpContext http, HumanCheckOutcome outcome)
        => http.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>()[
            outcome == HumanCheckOutcome.Unavailable ? "HumanCheck_Unavailable" : "HumanCheck_Refused"].Value;

    private IActionResult Refusal(ActionExecutingContext context, string message)
    {
        if (context.Controller is not Controller controller)
            return new ContentResult { StatusCode = StatusCodes.Status400BadRequest, ContentType = "text/plain; charset=utf-8", Content = message };

        MadarikControllerBase.SetNotice(controller.TempData, message, ToastKind.Error);
        if (RedirectTo is not null || View is null)
            return new LocalRedirectResult(RedirectTo ?? "/");

        // The reason once, as a toast; the views skip the inline summary then (AccountControllerBase.Refuse does the same).
        context.ModelState.AddModelError(string.Empty, message);
        controller.ViewData["ToastCarriesReason"] = true;
        return controller.View(View, FormModel(context));
    }

    /// <summary>The bound form model, so the page comes back with what was typed.</summary>
    private static object? FormModel(ActionExecutingContext context)
        => context.ActionArguments.Values.FirstOrDefault(v => v is not null and not CancellationToken and not string);
}
