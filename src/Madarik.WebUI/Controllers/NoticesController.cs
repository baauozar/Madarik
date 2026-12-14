using Madarik.Application.Features.Notices;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

/// <summary>The notification inbox: the page, opening one notice, and "Mark all as read". Every signed-in user has one.</summary>
[Authorize]
public sealed class NoticesController(ISender sender) : MadarikControllerBase
{
    [HttpGet("/account/notices")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        return View(await sender.Send(new GetMyNoticesQuery(page), ct));
    }

    /// <summary>
    /// The bell for the public header: public pages stay cache-safe and carry only an empty slot, which Scripts/public-bell.js
    /// fills from here after load. The same view component as the dashboards.
    /// </summary>
    [HttpGet("/account/notices/bell")]
    public IActionResult Bell()
    {
        Response.Headers.CacheControl = "no-store";
        return ViewComponent("NoticeBell");
    }

    /// <summary>Marks the notice read and goes to its page; a notice whose page is gone lands on the person's own dashboard.</summary>
    [HttpPost("/account/notices/{id:guid}/open")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(Guid id, CancellationToken ct)
    {
        var path = await sender.Send(new OpenNoticeCommand(id), ct);
        if (Url.IsLocalUrl(path)) return LocalRedirect(LocalUrl.Encode(path!));
        Notify(Text("Inbox_TargetGone"), ToastKind.Warning);
        return Redirect(User.IsInRole(Madarik.Domain.Constants.AppRoles.Admin) ? "/admin/dashboard"
            : User.IsInRole(Madarik.Domain.Constants.AppRoles.Instructor) ? "/instructor" : "/student");
    }

    [HttpPost("/account/notices/read-all")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReadAll(string? returnUrl, CancellationToken ct)
    {
        await sender.Send(new MarkAllNoticesReadCommand(), ct);
        Notify(Text("Inbox_MarkedAllRead"));
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(LocalUrl.Encode(returnUrl!)) : RedirectToAction(nameof(Index));
    }
}
