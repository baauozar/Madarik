using Madarik.Application.Features.Reports;
using Madarik.Domain.Enums;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

/// <summary>Lounge reports of the instructor's own courses; the query scopes the rows.</summary>
public sealed class ReportsController(ISender sender) : InstructorBaseController
{
    [HttpGet("/instructor/reports")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
        => View(new ReportsQueueModel(await sender.Send(new GetOpenReportsQuery(page), ct), "/instructor/reports", false));

    [HttpPost("/instructor/reports/dismiss")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Dismiss(ReportTarget target, Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new DismissReportsCommand(target, targetId), ct)) Notify(Text("Reports_Dismissed"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/instructor/reports/hide")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Hide(ReportTarget target, Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new HideReportedContentCommand(target, targetId), ct)) Notify(Text("Reports_Removed"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Closes every open report on a lesson whose video was reported. Nothing is deleted, so no confirmation.</summary>
    [HttpPost("/instructor/reports/resolve")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(Guid targetId, CancellationToken ct)
    {
        if (await sender.Send(new ResolveLessonReportsCommand(targetId), ct)) Notify(Text("Reports_Resolved"));
        else Notify(Text("Reports_AlreadyHandled"), ToastKind.Warning);
        return RedirectToAction(nameof(Index));
    }
}
