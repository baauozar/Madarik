using Madarik.Application.Features.SavedCourses;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Student.Controllers;

/// <summary>The student's saved list. The toggle on course pages is SavedCoursesController; this page lists and removes.</summary>
public sealed class SavedController(ISender sender) : StudentBaseController
{
    [HttpGet("/student/saved")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
        => View(await sender.Send(new GetMySavedCoursesQuery(page), ct));

    [HttpPost("/student/saved/{courseId:guid}/remove")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(Guid courseId, CancellationToken ct)
    {
        await sender.Send(new RemoveSavedCourseCommand(courseId), ct);
        Notify(Text("Wishlist_RemovedToast"));
        return RedirectToAction(nameof(Index));
    }
}
