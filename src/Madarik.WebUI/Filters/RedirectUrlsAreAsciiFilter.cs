using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// The last step for every own-site redirect an action answers with: the URL goes through <see cref="LocalUrl.Encode"/>, so
/// an Arabic slug or query in a returnUrl, a notice target or a canonical address never reaches the Location header as raw
/// non-ASCII (Kestrel throws). Runs after the filters that add to the URL.
/// </summary>
public sealed class RedirectUrlsAreAsciiFilter : IOrderedFilter, IResultFilter
{
    public int Order => int.MaxValue;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        switch (context.Result)
        {
            case LocalRedirectResult local:
                local.Url = LocalUrl.Encode(local.Url);
                break;
            case RedirectResult redirect:
                redirect.Url = LocalUrl.Encode(redirect.Url);
                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
