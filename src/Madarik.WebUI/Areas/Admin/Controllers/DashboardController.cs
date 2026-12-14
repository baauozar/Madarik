using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard;
using Madarik.Application.Features.Reports;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin/Dashboard/[action]/{id?}")]
public sealed class DashboardController(ISender sender) : AdminBaseController
{
    [HttpGet]
    [HttpGet("/admin")] // the attribute route above left the bare /admin to the 404 catch-all
    public async Task<IActionResult> Index([FromServices] IDashboardReadRepository readRepository, CancellationToken ct)
    {
        // The overview shows only what waits for a decision, five rows at most per list; "View all" leads to the full pages.
        var reviews = await readRepository.GetAdminCoursesPageAsync(CourseStatus.PendingReview, null, 1, QueueRows, ct);
        ViewData["ReviewQueue"] = reviews.Items;
        ViewData["ReviewTotal"] = reviews.TotalCount;
        ViewData["ReportQueue"] = (await sender.Send(new GetOpenReportsQuery(1), ct)).Items.Take(QueueRows).ToList();
        var applications = await sender.Send(new GetInstructorApplicationsPageQuery(InstructorApplicationStatus.Pending, 1, QueueRows), ct);
        ViewData["NewApplications"] = applications.Items;
        // The headers count everything waiting, not the five rows shown.
        ViewData["ReportTotal"] = await sender.Send(new GetOpenReportCountQuery(), ct);
        ViewData["ApplicationsTotal"] = applications.TotalCount;
        return View(await sender.Send(new GetAdminDashboardQuery(), ct));
    }

    private const int QueueRows = 5;
}
