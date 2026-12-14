using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// The anonymous account forms (sign-in, sign-up, resend activation, forgot and reset password) and the email-change
/// request answer the same page whether or not the address has an account, but the work behind that page differs: a
/// registered address can mean a database commit, a token and a mail in the outbox. Each path already does the same
/// expensive work where it can (the same password hashing, the per-address throttle before the lookup); this floor
/// hides what is left: the response is not sent before <see cref="SettingKey"/> milliseconds have passed since the
/// action started (default <see cref="DefaultMilliseconds"/>), so a few milliseconds of difference are not measurable.
/// The wait is asynchronous: it holds no thread. 0 turns it off (the test host).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UniformResponseTimeAttribute : Attribute, IAsyncActionFilter
{
    public const string SettingKey = "Security:UniformResponseMilliseconds";
    public const int DefaultMilliseconds = 400;
    private const int MaxMilliseconds = 5000;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var floor = FloorFrom(context.HttpContext.RequestServices.GetService<IConfiguration>());
        var started = Stopwatch.GetTimestamp();
        await next();

        var left = floor - Stopwatch.GetElapsedTime(started);
        if (left <= TimeSpan.Zero)
            return;

        try
        {
            await Task.Delay(left, context.HttpContext.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The visitor left: nothing is waiting for the answer.
        }
    }

    internal static TimeSpan FloorFrom(IConfiguration? configuration)
    {
        var milliseconds = configuration?.GetValue<int?>(SettingKey) ?? DefaultMilliseconds;
        return TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, 0, MaxMilliseconds));
    }
}
