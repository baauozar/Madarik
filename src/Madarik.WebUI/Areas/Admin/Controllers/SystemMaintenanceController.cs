using System.Security.Cryptography;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed class SystemMaintenanceController(
    IActivityLogger activityLogger,
    Mediator.ISender sender,
    ICurrentUser currentUser) : AdminBaseController
{
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpPost("/admin/maintenance/export-snapshot")]
    [EnableRateLimiting("forms")]
    public async Task<IActionResult> ExportSystemSnapshot(CancellationToken ct)
    {
        var data = await sender.Send(new GetSystemSnapshotDataQuery(), ct);

        var snapshot = new
        {
            SnapshotGeneratedAtUtc = UtcNow,
            GeneratedByAdmin = currentUser.Email ?? "admin",
            Environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production",
            TotalCategories = data.Categories.Count,
            TotalCourses = data.Courses.Count,
            TotalCoupons = data.Coupons.Count,
            data.Categories,
            data.Courses,
            data.Coupons
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(
            snapshot,
            new JsonSerializerOptions { WriteIndented = true });

        // Compute the SHA-256 hash of the backup file so tampering can be detected
        var hashHex = Convert.ToHexString(SHA256.HashData(jsonBytes));
        Response.Headers["X-Snapshot-SHA256"] = hashHex;

        await activityLogger.LogAsync("ExportSystemSnapshot", "System", "Snapshot", $"Exported full JSON system snapshot (SHA256: {hashHex[..16]}...)", ct);

        return File(
            jsonBytes,
            "application/json; charset=utf-8",
            $"madarik-system-snapshot-{UtcNow:yyyyMMdd-HHmm}.json");
    }
}
