using System.Diagnostics;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Constants;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Controllers;

// [AllowAnonymous] is per action, not on the class: on the class it would override [Authorize] on /healthz.
public sealed class SystemSeoAndHealthController(
    IAppDbContext dbContext,
    ILogger<SystemSeoAndHealthController> logger,
    IOptions<AppOptions> appOptions) : MadarikControllerBase
{
    [AllowAnonymous]
    [HttpGet("/robots.txt")]
    [OutputCache(PolicyName = Madarik.WebUI.Services.PublicOutputCache.StaticPolicy)] // one entry: no query, no host
    public IActionResult RobotsTxt()
    {
        // App:PublicBaseUrl like the sitemap and canonical links: the Host header is chosen by the client.
        var baseUrl = Madarik.WebUI.Formatting.SeoLinks.BaseUrl(appOptions.Value.PublicBaseUrl);
        var sb = new StringBuilder();
        sb.AppendLine("User-agent: *");
        sb.AppendLine("Allow: /");
        sb.AppendLine("Allow: /courses");
        sb.AppendLine("Allow: /instructors");
        sb.AppendLine("Allow: /blog");
        sb.AppendLine("Disallow: /admin/");
        sb.AppendLine("Disallow: /instructor/");
        sb.AppendLine("Disallow: /student/");
        sb.AppendLine("Disallow: /checkout/");
        sb.AppendLine("Disallow: /account/");
        sb.AppendLine($"Sitemap: {baseUrl}/sitemap.xml");

        return Content(sb.ToString(), "text/plain; charset=utf-8");
    }

    // Admin-only telemetry (dashboard badge + Audit page). Uptime monitors and the Docker HEALTHCHECK use /health/live and
    // /health/ready, which do not need sign-in; this one runs two COUNT queries, so anonymous callers must not reach it.
    [Authorize(Policy = AppPolicies.AdminOnly)]
    [RequiresStaffTwoFactor]   // outside the Admin area, so the area rule alone would not cover it
    [EnableRateLimiting("segmented")]
    [HttpGet("/healthz")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> HealthCheck(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var pendingOutboxCount = await dbContext.OutboxMessages
                .AsNoTracking()
                .CountAsync(o => o.ProcessedOnUtc == null && !o.IsDeadLetter, ct);

            var deadLetterCount = await dbContext.OutboxMessages
                .AsNoTracking()
                .CountAsync(o => o.IsDeadLetter, ct);

            sw.Stop();

            var status = deadLetterCount > 20 ? "Degraded" : "Healthy";
            var memoryMb = Math.Round(GC.GetTotalMemory(false) / (1024.0 * 1024.0), 2);

            return Ok(new
            {
                status,
                database = "Connected",
                dbLatencyMs = sw.ElapsedMilliseconds,
                outboxPending = pendingOutboxCount,
                outboxDeadLetters = deadLetterCount,
                managedMemoryMb = memoryMb,
                timestampUtc = UtcNow
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            logger.LogError(ex, "Health check failed after {ElapsedMs} ms", sw.ElapsedMilliseconds);
            return StatusCode(503, new
            {
                status = "Unhealthy",
                database = "Unreachable",
                dbLatencyMs = sw.ElapsedMilliseconds,
                timestampUtc = UtcNow
            });
        }
    }
}
