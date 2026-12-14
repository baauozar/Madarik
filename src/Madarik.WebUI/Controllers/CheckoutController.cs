using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Checkout;
using Madarik.Domain.Constants;
using Madarik.WebUI.Filters;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

// Enrollment is for student accounts (and admin) only: an instructor-only account used to pay and then be redirected to /student, which it cannot open.
[Authorize(Policy = AppPolicies.StudentOnly)]
public sealed class CheckoutController(
    ISender sender,
    ICurrentUser currentUser) : MadarikControllerBase
{
    [HttpGet("/checkout/{courseId:guid}")]
    [CouponAttemptLimit] // counts only requests that carry couponCode
    public async Task<IActionResult> Index(Guid courseId, [FromQuery] string? couponCode, CancellationToken ct)
    {
        var enrolledSlug = await sender.Send(new GetExistingEnrollmentSlugQuery(courseId), ct);
        if (enrolledSlug is not null)
        {
            Notify(Text("Checkout_AlreadyEnrolled"));
            return RedirectToAction("Index", "Classroom", new { area = "Student", courseSlug = enrolledSlug });
        }

        var preview = await sender.Send(new GetCheckoutPreviewQuery(
            courseId,
            couponCode,
            User.Identity?.Name), ct);

        return View(preview);
    }

    [EnableRateLimiting("forms")]
    [HttpPost("/checkout/pay")]
    [ValidateAntiForgeryToken]
    [CouponAttemptLimit] // a code posted here is checked too: same budget as the preview
    public async Task<IActionResult> Pay(
        [FromForm] Guid courseId,
        [FromForm] string? couponCode,
        CancellationToken ct)
    {
        var enrolledSlug = await sender.Send(new GetExistingEnrollmentSlugQuery(courseId), ct);
        if (enrolledSlug is not null)
        {
            Notify(Text("Checkout_AlreadyEnrolled"));
            return RedirectToAction("Index", "Classroom", new { area = "Student", courseSlug = enrolledSlug });
        }

        await sender.Send(new ProcessCourseCheckoutCommand(
            currentUser.UserId ?? string.Empty,
            User.Identity?.Name ?? string.Empty,
            courseId,
            couponCode), ct);

        Notify(Text("Checkout_DemoEnrollmentActivated"));

        // Straight into the classroom (first lesson): the goal "first lesson within two minutes of purchase".
        var slug = await sender.Send(new GetExistingEnrollmentSlugQuery(courseId), ct);
        return slug is null
            ? RedirectToAction("Index", "Dashboard", new { area = "Student" })
            : RedirectToAction("Index", "Classroom", new { area = "Student", courseSlug = slug });
    }

    /// <summary>
    /// A free course, posted from the course page: the same enrollment path as checkout (one transaction, a zero order),
    /// the same "forms" limit and antiforgery check, and no receipt page. A paid course goes to its checkout page.
    /// </summary>
    [EnableRateLimiting("forms")]
    [HttpPost("/checkout/free")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EnrollFree([FromForm] Guid courseId, CancellationToken ct)
    {
        var enrolledSlug = await sender.Send(new GetExistingEnrollmentSlugQuery(courseId), ct);
        if (enrolledSlug is not null)
        {
            Notify(Text("Checkout_AlreadyEnrolled"));
            return RedirectToAction("Index", "Classroom", new { area = "Student", courseSlug = enrolledSlug });
        }

        // A paid course (or one whose price changed after the page loaded) throws PaymentRequiredException: nothing is
        // created and ValidationExceptionFilter sends the student to that course's checkout page.
        await sender.Send(new ProcessCourseCheckoutCommand(
            currentUser.UserId ?? string.Empty,
            User.Identity?.Name ?? string.Empty,
            courseId,
            CouponCode: null)
        { FreeOnly = true }, ct);

        Notify(Text("Checkout_FreeEnrollmentActivated"));
        var slug = await sender.Send(new GetExistingEnrollmentSlugQuery(courseId), ct);
        return slug is null
            ? RedirectToAction("Index", "Dashboard", new { area = "Student" })
            : RedirectToAction("Index", "Classroom", new { area = "Student", courseSlug = slug });
    }
}
