using Madarik.Application.Features.Messages;
using Madarik.WebUI.Models.Contact;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// Every contact page a signed-in user gets carries their own open, refundable orders: the GET, a field
/// error, a daily-limit refusal, and the pages other filters render (a refused human check, the validation filter). A
/// result filter runs for all of them, so no path can forget the list. A visitor's page never gets it, so the
/// output-cached anonymous page has none.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AddsSignedInContactOrdersAttribute : Attribute, IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (http.User.Identity?.IsAuthenticated == true
            && context.Result is ViewResult { Model: ContactFormViewModel form }
            && !form.IsSignedIn)
        {
            form.IsSignedIn = true;
            form.Orders = await http.RequestServices.GetRequiredService<ISender>()
                .Send(new GetMyOpenRefundableOrdersQuery(), http.RequestAborted);
        }

        await next();
    }
}
