using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed record AdminAuditAndFinancePageViewModel(
    FinancialLedgerSummaryDto FinancialLedger,
    IReadOnlyList<AdminAuditLogItemDto> AuditLogs,
    IReadOnlyList<ActiveUserSessionDto> ActiveSessions,
    IReadOnlyDictionary<string, UserDisplayName> Names);

public sealed class AuditAndFinanceController(
    ISender sender,
    IActiveUserSessionTracker sessionTracker) : AdminBaseController
{
    // A short preview of the newest rows only; the full, filterable log lives on /admin/activity (linked from the panel).
    private const int RecentAuditRows = 5;

    [HttpGet("/admin/auditandfinance")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var ledger = await sender.Send(new GetFinancialLedgerQuery(null), ct);
        var auditLogs = await sender.Send(new GetAdminAuditLogsQuery(RecentAuditRows), ct);
        var activeSessions = sessionTracker.GetActiveSessions(60);
        var names = await sender.Send(new GetUserDisplayNamesQuery(activeSessions.Select(s => s.UserId).Distinct().ToList()), ct);

        return View(new AdminAuditAndFinancePageViewModel(
            ledger,
            auditLogs,
            activeSessions,
            names.ToDictionary(n => n.UserId)));
    }
    [HttpPost("/admin/auditandfinance/refund")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RefundOrder(
        Guid orderId,
        string? reason,
        CancellationToken ct)
    {
        // The whole atomic transaction runs inside RefundOrderCommandHandler
        var refunded = await sender.Send(new RefundOrderCommand(orderId, reason, IsRtl, ContactMessageId: null, RowVersion: null), ct);

        if (!refunded)
        {
            Notify(Text("Ctl_AdminAuditAndFinance_OrderNotFoundOrAlreadyRefunded"), ToastKind.Warning);
            return RedirectToAction(nameof(Index));
        }


        Notify(Text("Ctl_AdminAuditAndFinance_OrderRefundedAndEnrollmentRevokedAtomically"));

        return RedirectToAction(nameof(Index));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpGet("/admin/auditandfinance/export-csv")]
    public async Task<IActionResult> ExportPlatformLedgerCsv(CancellationToken ct)
    {
        var ledger = await sender.Send(new GetFinancialLedgerQuery(null, GetFinancialLedgerQuery.ExportRowLimit), ct);
        return File(LedgerCsv.Build(ledger.RecentOrders), "text/csv; charset=utf-8", $"madarik-platform-ledger-{UtcNow:yyyyMMdd}.csv");
    }
}
