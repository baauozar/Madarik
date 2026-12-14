using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// A form post refused with field errors re-renders its page; that page answers 400, not 200, on every form (some actions
/// set it, others did not). Only a view result for a POST with an invalid ModelState and no status chosen by the action.
/// </summary>
public sealed class RefusedFormStatusFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ViewResult { StatusCode: null } view
            && HttpMethods.IsPost(context.HttpContext.Request.Method)
            && !context.ModelState.IsValid
            && context.HttpContext.Response.StatusCode == StatusCodes.Status200OK)
        {
            view.StatusCode = StatusCodes.Status400BadRequest;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
