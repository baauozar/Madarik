using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class DashboardController(ISender sender, ICurrentUser currentUser) : InstructorBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty, WithAttentionCounts: true), ct));
}
