using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Madarik.WebUI.Filters;

public sealed class GracefulAntiforgeryExceptionFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is AntiforgeryValidationFailedResult)
        {
            var factory = context.HttpContext.RequestServices.GetService<ITempDataDictionaryFactory>();
            var tempData = factory?.GetTempData(context.HttpContext);

            if (tempData is not null)
            {
                var msg = HttpContextText.Text(context.HttpContext, "Notice_FormExpired");

                MadarikControllerBase.SetNotice(tempData, msg, ToastKind.Warning);
            }

            var back = SafeReferer.LocalPathOrNull(context.HttpContext.Request);
            context.Result = new LocalRedirectResult(back ?? "/account/login");
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
