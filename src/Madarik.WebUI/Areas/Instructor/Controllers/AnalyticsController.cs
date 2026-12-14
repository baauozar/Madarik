using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed record InstructorAnalyticsPageViewModel(
    IReadOnlyList<CourseWithCurriculumDto> MyCourses,
    Guid? ActiveCourseId,
    IReadOnlyList<LectureDropOffAnalyticsItemDto> DropOffItems,
    FinancialLedgerSummaryDto FinancialLedger);

public sealed class AnalyticsController(
    ISender sender,
    ICurrentUser currentUser) : InstructorBaseController
{
    [HttpGet("/instructor/analytics")]
    public async Task<IActionResult> Index(Guid? courseId, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(userId), ct);

        var selectedCourseId = courseId ?? dashboard.MyCourses.FirstOrDefault()?.Id;
        IReadOnlyList<LectureDropOffAnalyticsItemDto> dropOff = Array.Empty<LectureDropOffAnalyticsItemDto>();

        if (selectedCourseId.HasValue && selectedCourseId.Value != Guid.Empty)
        {
            dropOff = await sender.Send(new GetCourseDropOffAnalyticsQuery(selectedCourseId.Value), ct);
        }

        var ledger = await sender.Send(new GetFinancialLedgerQuery(userId), ct);

        return View(new InstructorAnalyticsPageViewModel(
            dashboard.MyCourses,
            selectedCourseId,
            dropOff,
            ledger));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpGet("/instructor/analytics/export-csv")]
    public async Task<IActionResult> ExportLedgerCsv(CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var ledger = await sender.Send(new GetFinancialLedgerQuery(userId, GetFinancialLedgerQuery.ExportRowLimit), ct);
        return File(LedgerCsv.Build(ledger.RecentOrders), "text/csv; charset=utf-8", $"madarik-instructor-ledger-{UtcNow:yyyyMMdd}.csv");
    }
}
