using Madarik.Application.Features.Admin;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin/Reviews/[action]/{id?}")]
public sealed class ReviewsController(ISender sender) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, string? q = null, CancellationToken ct = default)
    {
        ViewData["Search"] = q;
        return View(await sender.Send(new GetAdminReviewsPageQuery(Math.Max(1, page), q), ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid reviewId, CancellationToken ct)
    {
        var slug = await sender.Send(new DeleteCourseReviewCommand(reviewId), ct);
        if (slug is null)
        {
            Notify(Text("Ctl_AdminReviews_NotFound"), ToastKind.Warning);
            return RedirectToAction(nameof(Index));
        }

        Notify(Text("Ctl_AdminReviews_Deleted"));
        return RedirectToAction(nameof(Index));
    }
}
