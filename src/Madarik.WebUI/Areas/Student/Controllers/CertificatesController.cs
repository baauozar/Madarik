using Madarik.Application.Features.Student;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed record StudentCertificateItemViewModel(
    Guid EnrollmentId,
    string VerificationCode,
    string CourseTitleEn,
    string CourseTitleAr,
    string CourseSlug,
    string InstructorNameEn,
    string InstructorNameAr,
    DateTime CompletedAtUtc);

public sealed class CertificatesController(ISender sender) : StudentBaseController
{
    [HttpGet("/student/certificates")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var certs = await sender.Send(new GetMyCertificatesQuery(), ct);

        var items = certs.Select(c => new StudentCertificateItemViewModel(
            c.EnrollmentId,
            c.VerificationCode,
            c.CourseTitleEn,
            c.CourseTitleAr,
            c.CourseSlug,
            c.InstructorNameEn,
            c.InstructorNameAr,
            c.CompletedAtUtc)).ToList();

        return View(items);
    }
}
