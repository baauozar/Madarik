using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Courses;
using Madarik.WebUI.Extensions;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous]
[EnableRateLimiting("verify-cert")]
public sealed class VerifyCertificateController(
    ISender sender,
    ICertificatePdfGenerator pdfGenerator) : MadarikControllerBase
{
    [HttpGet("/verify/{certificateCode?}")]
    public async Task<IActionResult> Verify([FromRoute] string? certificateCode, [FromQuery] string? code, CancellationToken ct)
    {
        // The search form sends ?code=... and we turn it into a clean URL
        if (string.IsNullOrWhiteSpace(certificateCode) && !string.IsNullOrWhiteSpace(code))
            return LocalRedirect($"/verify/{Uri.EscapeDataString(code.Trim().ToUpperInvariant())}");

        var dto = await sender.Send(new VerifyCertificateQuery(certificateCode), ct);
        ViewData["HasQuery"] = !string.IsNullOrWhiteSpace(certificateCode);
        // A certificate page names a person: a shared link must not put that name in search results. The empty form stays indexable.
        if (!string.IsNullOrWhiteSpace(certificateCode))
            KeepOutOfSearch();

        if (dto.IsFound)
        {
            using var generator = new QRCoder.QRCodeGenerator();
            using var data = generator.CreateQrCode(dto.VerificationUrl, QRCoder.QRCodeGenerator.ECCLevel.M);
            var png = new QRCoder.PngByteQRCode(data).GetGraphic(6);
            ViewData["QrDataUri"] = "data:image/png;base64," + Convert.ToBase64String(png);
        }

        // A wrong code keeps the friendly page (the same shape as a correct one) but answers 404, so a crawler or a link
        // checker never records an unknown address as a real page.
        if (!dto.IsFound && !string.IsNullOrWhiteSpace(certificateCode))
            Response.StatusCode = StatusCodes.Status404NotFound;
        return View(dto);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [RequestTimeout(SiteServiceRegistration.SlowRequestPolicy)]
    [HttpGet("/verify/{certificateCode}/pdf")]
    [EnableRateLimiting(RateLimitingExtensions.CertificatePdfPolicy)] // per IP, before the server-wide generation cap
    public async Task<IActionResult> DownloadPdf([FromRoute] string certificateCode, CancellationToken ct)
    {
        KeepOutOfSearch();
        var dto = await sender.Send(new VerifyCertificateQuery(certificateCode), ct);
        if (!dto.IsFound)
        {
            // Consistent status page shape when PDF is requested for an unknown code
            ViewData["HasQuery"] = true;
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("Verify", dto);
        }

        // A refund or account deletion can commit while this PDF is being written: the generator asks again afterwards
        // and removes the file if the code no longer verifies.
        byte[] pdfBytes = await pdfGenerator.GetOrGenerateCertificatePdfAsync(
            dto,
            async token => (await sender.Send(new VerifyCertificateQuery(certificateCode), token)).IsFound,
            ct,
            signedInUserId: User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null);
        // A fixed name: MVC logs FileDownloadName at Information, and the code names a person.
        return File(pdfBytes, "application/pdf", "madarik-certificate.pdf");
    }

    /// <summary>The header covers the PDF too (it has no meta tag); the page also gets the robots meta tag.</summary>
    private void KeepOutOfSearch()
    {
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        ViewData["NoIndex"] = true;
    }
}
