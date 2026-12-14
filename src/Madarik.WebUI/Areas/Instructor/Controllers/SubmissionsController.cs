using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class SubmissionsController(
    ISender sender,
    ICurrentUser currentUser) : InstructorBaseController
{
    [HttpGet("/instructor/submissions")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var items = await sender.Send(new GetInstructorSubmissionsQuery(userId), ct);
        return View(items);
    }

    [HttpPost("/instructor/submissions/review")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(
        Guid submissionId,
        SubmissionStatus newStatus,
        [FromForm(Name = "feedback")] string? feedback,
        CancellationToken ct)
    {
        // Ownership + saving + the student's email + the real-time notice are inside ReviewProjectSubmissionCommand,
        // together with a default text in the student's language if the instructor leaves the feedback empty.
        await sender.Send(new ReviewProjectSubmissionCommand(submissionId, newStatus, feedback), ct);

        Notify(Text("Ctl_InstructorSubmissions_CodeReviewSavedAndStudentNotified"));
        return RedirectToAction(nameof(Index));
    }
}
