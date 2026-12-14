using System.Text;
using Madarik.Application.Features.Admin;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>
/// The full activity log: sign-ins and sign-outs, failed sign-in attempts, and every add/edit/delete on content, with the user, IP and time.
/// </summary>
public sealed class ActivityController(ISender sender) : AdminBaseController
{
    [HttpGet("/admin/activity")]
    public async Task<IActionResult> Index(
        [FromQuery] string? user,
        [FromQuery] string? action,
        [FromQuery] string? entity,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? days,
        [FromQuery] int page = 1,
        CancellationToken ct = default)
    {
        from ??= PeriodStart(days);
        var model = await sender.Send(new GetActivityLogQuery(new ActivityLogFilter(
            user, action, entity,
            from?.ToUniversalTime(), to?.ToUniversalTime(),
            Math.Max(1, page), 50)), ct);

        ViewData["FilterUser"] = user;
        ViewData["FilterAction"] = action;
        ViewData["FilterEntity"] = entity;
        ViewData["FilterFrom"] = from?.ToString("yyyy-MM-dd");
        ViewData["FilterTo"] = to?.ToString("yyyy-MM-dd");
        ViewData["FilterDays"] = PeriodStart(days) is null ? null : days;

        return View(model);
    }

    /// <summary>The periods the filter offers (a native date box shows the browser's own order, e.g. mm/dd/yyyy).</summary>
    public static readonly int[] Periods = [1, 7, 30, 90];

    /// <summary>The first UTC day of the last <paramref name="days"/> days, today included; null for any other value.</summary>
    private DateTime? PeriodStart(int? days)
        => days is { } d && Array.IndexOf(Periods, d) >= 0
            ? DateTime.SpecifyKind(UtcNow.Date.AddDays(1 - d), DateTimeKind.Utc)
            : null;

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpGet("/admin/activity/export-csv")]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] string? user,
        [FromQuery] string? action,
        [FromQuery] string? entity,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? days,
        CancellationToken ct = default)
    {
        from ??= PeriodStart(days);
        var model = await sender.Send(new GetActivityLogQuery(new ActivityLogFilter(
            user, action, entity, from?.ToUniversalTime(), to?.ToUniversalTime(), 1, 500)), ct);

        var sb = new StringBuilder();
        sb.AppendLine("OccurredAtUtc,User,Action,Entity,EntityId,Details,IP");
        foreach (var i in model.Items)
        {
            sb.AppendLine(string.Join(",",
                SecuritySanitizer.SafeCsvCell(i.OccurredAtUtc.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                SecuritySanitizer.SafeCsvCell(i.ActorEmail),
                SecuritySanitizer.SafeCsvCell(i.ActionName),
                SecuritySanitizer.SafeCsvCell(i.EntityName),
                SecuritySanitizer.SafeCsvCell(i.EntityId),
                SecuritySanitizer.SafeCsvCell(i.Details),
                SecuritySanitizer.SafeCsvCell(i.IpAddress)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"activity-log-{UtcNow:yyyyMMdd-HHmm}.csv");
    }
}
