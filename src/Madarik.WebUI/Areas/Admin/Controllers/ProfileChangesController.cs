using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>
/// The review of instructor profile edits: the queue, the side-by-side page, approve and reject. The handlers check the
/// admin role again and answer "not found" to anyone else; a stale page is refused like any stale edit form.
/// </summary>
public sealed class ProfileChangesController(ISender sender) : AdminBaseController
{
    private const int PageSize = 20;

    [HttpGet("/admin/profile-changes")]
    public async Task<IActionResult> Index([FromQuery] int page = 1, CancellationToken ct = default)
    {
        var result = await sender.Send(new GetPendingProfileChangesQuery(Math.Max(1, page), PageSize), ct);
        return View(new AdminProfileChangesPageViewModel
        {
            Items = result.Items,
            CurrentPage = result.CurrentPage,
            TotalPages = result.TotalPages,
            TotalCount = result.TotalCount
        });
    }

    [HttpGet("/admin/profile-changes/{id:guid}")]
    public async Task<IActionResult> Review(Guid id, [FromQuery] int reject = 0, CancellationToken ct = default)
    {
        var change = await sender.Send(new GetProfileChangeForReviewQuery(id), ct);
        return View(new AdminProfileChangeReviewViewModel { Change = change, OpenReject = reject == 1 });
    }

    [HttpPost("/admin/profile-changes/approve")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(
        [FromForm] Guid requestId,
        [FromForm] byte[]? requestRowVersion,
        [FromForm] byte[]? profileRowVersion,
        CancellationToken ct)
    {
        await sender.Send(new ApproveInstructorProfileChangeCommand(requestId, requestRowVersion, profileRowVersion), ct);
        Notify(Text("Ctl_AdminProfileChanges_Approved"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/profile-changes/reject")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(RejectProfileChangeFormViewModel model, CancellationToken ct)
    {
        // The validator enforces the same rule; this gives a translated notice and reopens the dialog on the review page.
        if (!ModelState.IsValid || model.Reason.Trim().Length < RejectInstructorProfileChangeCommandValidator.MinReasonLength)
        {
            Notify(Text("Ctl_AdminProfileChanges_ReasonRequired"), ToastKind.Warning);
            return model.RequestId == Guid.Empty
                ? RedirectToAction(nameof(Index))
                : RedirectToAction(nameof(Review), new { id = model.RequestId, reject = 1 });
        }

        await sender.Send(new RejectInstructorProfileChangeCommand(model.RequestId, model.Reason, model.RequestRowVersion), ct);
        Notify(Text("Ctl_AdminProfileChanges_Rejected"));
        return RedirectToAction(nameof(Index));
    }
}
