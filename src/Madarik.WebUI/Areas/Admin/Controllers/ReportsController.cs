using Madarik.Application.Features.Reports;
using Madarik.Domain.Enums;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>Reported blog comments and lounge messages: dismiss a report, or hide what was reported.</summary>
public sealed class ReportsController(ISender sender) : AdminBaseController
{
    [HttpGet("/admin/reports")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
        => View(new ReportsQueueModel(await sender.Send(new GetOpenReportsQuery(page), ct), "/admin/reports", true));

    [HttpPost("/admin/reports/dismiss")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Dismiss(ReportTarget target, Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new DismissReportsCommand(target, targetId), ct)) Notify(Text("Reports_Dismissed"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/reports/hide")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Hide(ReportTarget target, Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new HideReportedContentCommand(target, targetId), ct)) Notify(Text("Reports_Removed"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Closes every open report on a lesson whose video was reported. Nothing is deleted, so no confirmation.</summary>
    [HttpPost("/admin/reports/resolve")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new ResolveLessonReportsCommand(targetId), ct)) Notify(Text("Reports_Resolved"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }
}
