using Madarik.Application.Features.Reports;
using Madarik.Domain.Enums;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

/// <summary>
/// The shared report dialog posts here. Any signed-in reader may report; the
/// command decides what that person may see, so an item they cannot reach answers not found.
/// </summary>
[Authorize]
[EnableRateLimiting("forms")]
public sealed class ReportsController(ISender sender) : MadarikControllerBase
{
    [HttpPost("/reports")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromForm] ReportTarget target, [FromForm] Guid targetId, [FromForm] ReportReason reason,
        [FromForm] string? note, [FromForm] string? returnUrl, CancellationToken ct)
    {
        var outcome = await sender.Send(new ReportContentCommand(target, targetId, reason, note), ct);
        switch (outcome)
        {
            case ReportOutcome.OwnContent: Notify(Text("Report_OwnContent"), ToastKind.Warning); break;
            case ReportOutcome.TooMany: Notify(Text("Report_TooMany"), ToastKind.Warning); break;
            default: Notify(Text("Report_Thanks")); break; // a repeat looks the same: the reporter is never told more
        }
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(LocalUrl.Encode(returnUrl!)) : RedirectToAction("Index", "Home");
    }
}
