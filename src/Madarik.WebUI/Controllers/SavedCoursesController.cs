using Madarik.Application.Features.SavedCourses;
using Madarik.Domain.Constants;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

/// <summary>
/// The "Save for later" button, called by Scripts/save-courses.js. Pages stay cache-safe: they carry only the
/// button, and the pressed state is read here after load, for a signed-in student only (never cached).
/// </summary>
[Authorize(Policy = AppPolicies.StudentOnly)]
public sealed class SavedCoursesController(ISender sender) : MadarikControllerBase
{
    [HttpGet("/saved-courses/ids")]
    public async Task<IActionResult> Ids(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Json(await sender.Send(new GetMySavedCourseIdsQuery(), ct));
    }

    [EnableRateLimiting("forms")]
    [HttpPost("/saved-courses/{courseId:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Guid courseId, CancellationToken ct)
    {
        var outcome = await sender.Send(new SaveCourseCommand(courseId), ct);
        return Json(outcome switch
        {
            SaveCourseOutcome.Saved => new SaveAnswer(true, Text("Wishlist_SavedToast"), false),
            SaveCourseOutcome.AlreadySaved => new SaveAnswer(true, null, false),
            SaveCourseOutcome.ListFull => new SaveAnswer(false, Text("Wishlist_Full"), true),
            _ => new SaveAnswer(false, null, false)
        });
    }

    [EnableRateLimiting("forms")]
    [HttpPost("/saved-courses/{courseId:guid}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(Guid courseId, CancellationToken ct)
    {
        await sender.Send(new RemoveSavedCourseCommand(courseId), ct);
        return Json(new SaveAnswer(false, Text("Wishlist_RemovedToast"), false));
    }

    private sealed record SaveAnswer(bool Saved, string? Message, bool Warning);
}
