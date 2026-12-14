using Madarik.Application.Features.Instructors;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class EnrollmentsController(
    ISender sender) : InstructorBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        return View(await sender.Send(new GetInstructorRecentEnrollmentsQuery(), ct));
    }
}
