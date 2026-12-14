using Madarik.WebUI.Controllers;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// Counts an action against the caller's coupon budget when its bound <c>couponCode</c> argument is not blank: the
/// checkout preview (query) and the payment (form) share one <see cref="CouponAttemptLimiter"/>, so paying with a code
/// is no way around the preview's limit. Read after model binding, so the form is read asynchronously by MVC. A refusal
/// answers like the rate limiter: 429 with Retry-After, or back to the page with a notice for a browser form.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CouponAttemptLimitAttribute : Attribute, IAsyncActionFilter
{
    public const string ArgumentName = "couponCode";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionArguments.TryGetValue(ArgumentName, out var value) && value is string code && !string.IsNullOrWhiteSpace(code))
        {
            var http = context.HttpContext;
            using var lease = http.RequestServices.GetRequiredService<CouponAttemptLimiter>().Acquire(http);
            if (!lease.IsAcquired)
            {
                var rejection = RateLimitingExtensions.DescribeRejection(http, lease, RateLimitingExtensions.CouponPreviewPolicy);
                if (rejection.IsBrowserFormPost && context.Controller is Controller controller)
                {
                    MadarikControllerBase.SetNotice(controller.TempData, rejection.Message, ToastKind.Warning);
                    http.Response.Headers.Location = rejection.ReturnUrl;
                    context.Result = new StatusCodeResult(StatusCodes.Status303SeeOther);
                }
                else
                {
                    context.Result = new ContentResult
                    {
                        StatusCode = StatusCodes.Status429TooManyRequests,
                        ContentType = "text/plain; charset=utf-8",
                        Content = rejection.Message
                    };
                }
                return;
            }
        }

        await next();
    }
}
