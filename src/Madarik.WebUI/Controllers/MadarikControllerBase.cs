using System.Globalization;
using Madarik.Application.Common.Exceptions;
using Madarik.WebUI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Controllers;

/// <summary>
/// The base of all the platform's controllers: the current UI language and post-redirect notices (PRG).
/// All fixed texts are in Resources/SharedResource.{en,ar}.resx (no bilingual text inside controllers).
/// </summary>
public abstract class MadarikControllerBase : Controller
{
    /// <summary>The notice key shown by _DashboardLayout and StatusToast.</summary>
    public const string NoticeKey = "DashboardNotice";

    protected static bool IsRtl => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>The current time from the injected TimeProvider (never UtcNow directly), so tests control it.</summary>
    protected DateTime UtcNow =>
        (HttpContext?.RequestServices?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private IStringLocalizer<SharedResource>? localizer;

    /// <summary>Text from SharedResource.{en,ar}.resx in the current UI language (with {0} arguments when needed).</summary>
    protected string Text(string key, params object?[] args)
    {
        localizer ??= HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
        return args.Length == 0 ? localizer[key].Value : localizer[key, Array.ConvertAll(args, a => a ?? string.Empty)].Value;
    }

    /// <summary>The notice kind is set explicitly (not guessed from a symbol at the start of the text; symbols are banned in texts).</summary>
    public const string ToastTypeKey = "ToastType";

    /// <summary>A notice shown after a redirect (text from Text(...) or a ready message from the Application layer).</summary>
    protected void Notify(string message, ToastKind kind = ToastKind.Success) => SetNotice(TempData, message, kind);

    /// <summary>The current password was refused: "wrong password", or "locked" once the failures locked the account.</summary>
    protected void NotifyPasswordRefused(bool lockedOut)
        => Notify(Text(lockedOut ? "Ctl_SiteAccount_AccountTemporarilyLockedDueToMultiple" : "Ctl_SiteAccountSecurity_WrongPassword"), ToastKind.Error);

    /// <summary>
    /// A refused create form re-renders its page instead of redirecting: each reason goes under its field (ModelState keys
    /// match the form names, case ignored) and the shared field partials refill what was typed.
    /// </summary>
    protected void KeepRefusedForm(ValidationException refused)
    {
        foreach (var (field, messages) in refused.Errors)
            foreach (var message in messages)
                ModelState.AddModelError(field, message);
        Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest;
    }

    /// <summary>
    /// A refused edit in one row of a list: the row's form opens again with what was typed and the reasons
    /// (<see cref="InlineEditState"/>), without leaking the values into the page's other forms.
    /// </summary>
    protected void KeepRefusedRowEdit(Guid itemId, ValidationException refused)
        => KeepRefusedRowEdit(itemId, refused.Errors.SelectMany(e => e.Value));

    /// <summary>The same for a row form refused by model binding (the view model's own limits).</summary>
    protected void KeepRefusedRowEdit(Guid itemId)
        => KeepRefusedRowEdit(itemId, ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));

    private void KeepRefusedRowEdit(Guid itemId, System.Collections.Generic.IEnumerable<string> reasons)
    {
        var typed = Request.Form.Keys
            .Where(k => !k.StartsWith("__", StringComparison.Ordinal))
            .ToDictionary(k => k, k => Request.Form[k].ToString(), StringComparer.OrdinalIgnoreCase);
        ViewData[InlineEditState.Key] = new InlineEditState(itemId, typed,
            reasons.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList());
        ModelState.Clear();
        Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest;
    }

    /// <summary>
    /// A limit refused the post and the page is shown again: 429, with Retry-After when the handler knows when a place
    /// frees (the same header the rate limiter middleware writes, through <see cref="SetRetryAfter"/>).
    /// </summary>
    protected void RespondTooManyRequests(TimeSpan? retryAfter)
    {
        Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status429TooManyRequests;
        if (retryAfter is { } wait)
            SetRetryAfter(Response, wait);
    }

    /// <summary>Writes Retry-After in whole seconds, rounded up and at least 1; returns the seconds written.</summary>
    public static int SetRetryAfter(Microsoft.AspNetCore.Http.HttpResponse response, TimeSpan wait)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return seconds;
    }

    /// <summary>The same as Notify, for filters and middleware that do not inherit this controller.</summary>
    public static void SetNotice(ITempDataDictionary tempData, string message, ToastKind kind)
    {
        tempData[NoticeKey] = message;
        tempData[ToastTypeKey] = kind.ToString().ToLowerInvariant();
    }
}

public enum ToastKind { Success, Info, Warning, Error }
