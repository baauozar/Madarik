using System.Text;
using Madarik.Application.Features.Admin;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed record AdminEnrollmentsPageViewModel(
    string? SearchQuery,
    string StatusFilter,
    int TotalCount,
    int CompletedCount,
    IReadOnlyList<AdminEnrollmentItemDto> Enrollments,
    int CurrentPage = 1,
    int TotalPages = 1,
    int FilteredCount = 0);

public sealed class EnrollmentsController(ISender sender) : AdminBaseController
{
    [HttpGet("/admin/enrollments")]
    public async Task<IActionResult> Index(
        string? q,
        string status = "all",
        int page = 1,
        CancellationToken ct = default)
    {
        var normalizedStatus = (status ?? "all").Trim().ToLowerInvariant();
        if (normalizedStatus is not ("all" or "inprogress" or "completed"))
            normalizedStatus = "all";

        // Search, filtering and paging happen in the database (GetAdminEnrollmentsPageQuery)
        var result = await sender.Send(new GetAdminEnrollmentsPageQuery(q, normalizedStatus, Math.Max(1, page)), ct);

        return View(new AdminEnrollmentsPageViewModel(
            q,
            normalizedStatus,
            result.TotalCount,
            result.CompletedCount,
            result.Items,
            result.Page,
            result.TotalPages,
            result.FilteredCount));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpGet("/admin/enrollments/export-csv")]
    public async Task<IActionResult> ExportCsv(CancellationToken ct)
    {
        var allEnrollments = await sender.Send(new GetAdminEnrollmentsQuery(5000), ct);
        var sb = new StringBuilder();
        sb.AppendLine("StudentName,CourseTitleEn,CourseTitleAr,ProgressPercentage,IsCompleted,CertificateCode,EnrolledAtUtc");

        foreach (var e in allEnrollments)
        {
            var student = SecuritySanitizer.SafeCsvCell(e.StudentName);
            var titleEn = SecuritySanitizer.SafeCsvCell(e.CourseTitleEn);
            var titleAr = SecuritySanitizer.SafeCsvCell(e.CourseTitleAr);
            var code = SecuritySanitizer.SafeCsvCell(e.CertificateVerificationCode ?? "");

            sb.AppendLine($"{student},{titleEn},{titleAr},{e.ProgressPercentage},{e.IsCompleted},{code},{e.EnrolledAtUtc:yyyy-MM-dd HH:mm}");
        }

        var bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(sb.ToString()))
            .ToArray();

        return File(bytes, "text/csv; charset=utf-8", $"madarik-enrollments-{UtcNow:yyyyMMdd}.csv");
    }
}
