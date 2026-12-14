using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>Student testimonials shown on the home page: add / edit / delete.</summary>
public sealed class TestimonialsController(
    ISender sender) : AdminBaseController
{

    [HttpGet("/admin/testimonials")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var items = await sender.Send(new GetAllTestimonialsQuery(), ct);

        return View(items);
    }

    [HttpPost("/admin/testimonials/create")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromForm] string studentNameEn, [FromForm] string studentNameAr,
        [FromForm] string quoteEn, [FromForm] string quoteAr,
        [FromForm] string? avatarUrl, [FromForm] int displayOrder,
        CancellationToken ct)
    {
        await sender.Send(new CreateTestimonialCommand(
            studentNameEn, studentNameAr, quoteEn, quoteAr,
            avatarUrl,
            displayOrder), ct);

        Notify(Text("Ctl_AdminTestimonials_TestimonialAdded"));
        return Redirect("/admin/testimonials");
    }

    [HttpPost("/admin/testimonials/update")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(
        [FromForm] Guid testimonialId,
        [FromForm] string studentNameEn, [FromForm] string studentNameAr,
        [FromForm] string quoteEn, [FromForm] string quoteAr,
        [FromForm] string? avatarUrl, [FromForm] int displayOrder,
        [FromForm] byte[]? rowVersion,
        CancellationToken ct)
    {
        var ok = await sender.Send(new UpdateTestimonialCommand(
            testimonialId, studentNameEn, studentNameAr, quoteEn, quoteAr, avatarUrl, displayOrder, rowVersion), ct);

        Notify(ok
            ? Text("Ctl_AdminTestimonials_ChangesSaved")
            : Text("Ctl_AdminTestimonials_ItemNotFound"),
            ok ? ToastKind.Success : ToastKind.Warning);
        return Redirect("/admin/testimonials");
    }

    [HttpPost("/admin/testimonials/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete([FromForm] Guid testimonialId, CancellationToken ct)
    {
        await sender.Send(new DeleteTestimonialCommand(testimonialId), ct);
        Notify(Text("Ctl_AdminTestimonials_Deleted"));
        return Redirect("/admin/testimonials");
    }
}
