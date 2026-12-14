using Madarik.Application.Features.Notices;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.ViewComponents;

/// <summary>The bell in the dashboard top bar: unread count and the 30 newest notices.</summary>
public sealed class NoticeBellViewComponent(ISender sender) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
        => View(await sender.Send(new GetMyNoticeMenuQuery(), HttpContext.RequestAborted));
}
