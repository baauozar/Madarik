using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Models;
using Madarik.Application.Features.Courses.Commands.ChangeStatus;
using Madarik.Application.Features.Courses.Commands.CreateCourse;
using Madarik.Application.Features.Courses.Commands.DeleteCourse;
using Madarik.Application.Features.Courses.Commands.SetPopular;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Application.Features.Courses.Queries.GetCourseForAdminEdit;
using Madarik.Application.Features.Courses.Queries.GetCourseForReview;
using Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard;
using Madarik.Domain.Enums;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Courses;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed class CoursesController(
    ISender sender) : AdminBaseController
{
    private const int PageSize = 20;

    [HttpGet("/admin/courses")]
    public async Task<IActionResult> Index(
        [FromQuery] CourseStatus? status,
        [FromQuery] string? q,
        [FromServices] IDashboardReadRepository readRepository,
        [FromQuery] int page = 1,
        CancellationToken ct = default)
    {
        var categories = await sender.Send(new GetAdminCategoriesQuery(), ct);
        var instructors = await sender.Send(new GetInstructorOptionsQuery(), ct);
        // Real pagination on every course, not just the last 20
        var paged = await readRepository.GetAdminCoursesPageAsync(status, q, page, PageSize, ct);
        ViewData["Search"] = q;

        var model = new AdminCoursesPageViewModel
        {
            Courses = paged.Items,
            AllCategories = categories,
            AllInstructors = instructors,
            FilterStatus = status,
            CurrentPage = paged.CurrentPage,
            TotalPages = paged.TotalPages
        };

        return View(nameof(Index), model);
    }

    /// <summary>The whole course as a student would meet it, whatever its status, with Publish and Reject beside it.</summary>
    [HttpGet("/admin/courses/{id:guid}/review")]
    public async Task<IActionResult> Review(Guid id, CancellationToken ct)
        => View(await sender.Send(new GetCourseForReviewQuery(id), ct));

    /// <summary>"Edit details": the instructor's detail form for a course in any status; no curriculum, owner, address or "Popular" here.</summary>
    [HttpGet("/admin/courses/{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var course = await sender.Send(new GetCourseForAdminEditQuery(id), ct);
        ViewData["CourseStatus"] = course.Status;
        ViewData["CourseOwner"] = course.InstructorNameEn;
        return View(CourseDetailsFormViewModel.FromDto(course, await sender.Send(new GetAdminCategoriesQuery(), ct)));
    }

    [HttpPost("/admin/courses/{id:guid}/edit")]
    [EnableRateLimiting("forms")]   // a cover upload is re-encoded on the server
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, CourseDetailsFormViewModel model, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            await using var stream = model.ThumbnailFile?.OpenReadStream();
            var upload = model.ThumbnailFile is { Length: > 0 } && stream is not null
                ? new FileUpload(stream, model.ThumbnailFile.FileName, model.ThumbnailFile.Length, model.ThumbnailFile.ContentType)
                : null;

            try
            {
                // The same command as the instructor's form: no instructor, link or "Popular" is sent, so none of them changes,
                // and an admin's save leaves a published course published.
                await sender.Send(new UpdateCourseCommand(
                    id, model.TitleEn, model.TitleAr, null, model.DescriptionEn, model.DescriptionAr, model.Price!.Value,
                    model.ThumbnailUrl, model.PromoVideoEmbedUrl, model.CategoryId,
                    ThumbnailUpload: upload,
                    RowVersion: model.RowVersion,
                    SequentialLectures: model.SequentialLectures,
                    CapstoneEnabled: model.CapstoneEnabled,
                    CapstoneBriefEn: model.CapstoneBriefEn,
                    CapstoneBriefAr: model.CapstoneBriefAr), ct);

                Notify(Text("Ctl_AdminCourses_DetailsSaved"));
                return RedirectToAction(nameof(Index));
            }
            catch (ValidationException refused)
            {
                KeepRefusedForm(refused);
            }
        }

        // Refused: the form again with what was typed and the reasons under the fields.
        var current = await sender.Send(new GetCourseForAdminEditQuery(id), ct);
        ViewData["CourseStatus"] = current.Status;
        ViewData["CourseOwner"] = current.InstructorNameEn;
        model.CourseId = id;
        model.AvailableCategories = await sender.Send(new GetAdminCategoriesQuery(), ct);
        return View(model);
    }

    public const string NewCourseDialog = "modalAdminNewCourse";

    // ───────────── Create a course from the admin panel (the "Publish New Course" window) ─────────────
    [HttpPost("/admin/courses/create")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromForm] string titleEn,
        [FromForm] string titleAr,
        [FromForm] string? slug,
        [FromForm] decimal price,
        [FromForm] string? thumbnailUrl,
        [FromForm] string promoVideoEmbedUrl,
        [FromForm] Guid categoryId,
        [FromForm] Guid? instructorProfileId,
        [FromForm] string descriptionEn,
        [FromForm] string descriptionAr,
        [FromForm] bool isPopular,
        [FromServices] IDashboardReadRepository readRepository,
        CancellationToken ct)
    {
        try
        {
            await sender.Send(new CreateCourseCommand
            {
                TitleEn = titleEn,
                TitleAr = titleAr,
                CustomSlugEn = string.IsNullOrWhiteSpace(slug) ? null : slug,
                DescriptionEn = descriptionEn,
                DescriptionAr = descriptionAr,
                Price = price,
                FallbackThumbnailUrl = thumbnailUrl,
                PromoVideoEmbedUrl = promoVideoEmbedUrl,
                CategoryId = categoryId,
                TargetInstructorProfileId = instructorProfileId,
                IsPopular = isPopular
            }, ct);
        }
        catch (ValidationException refused)
        {
            // The courses page again with the dialog open, the course as typed and each reason under its field.
            KeepRefusedForm(refused);
            ViewData[InstructorsController.ReopenDialogKey] = NewCourseDialog;
            return await Index(null, null, readRepository, 1, ct);
        }


        Notify(Text("Ctl_AdminCourses_CourseCreatedAsDraftAddSections"));
        return RedirectToAction(nameof(Index));
    }

    // ───────────── Table buttons: publish / reject / archive ─────────────
    [HttpPost("/admin/courses/publish")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Publish([FromForm] Guid courseId, [FromForm] byte[]? rowVersion, CancellationToken ct)
        => ChangeStatus(courseId, CourseStatus.Published, null, rowVersion, ct);

    [HttpPost("/admin/courses/reject-to-draft")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectToDraft([FromForm] Guid courseId, [FromForm] string? reviewNotes, [FromForm] byte[]? rowVersion, [FromForm] bool fromReview, CancellationToken ct)
    {
        // The instructor sees the reason in their course list: a rejection without a reason leaves them not knowing what to fix.
        // The validator enforces the same rule; this check only gives a translated message instead of the English validation message.
        if ((reviewNotes ?? string.Empty).Trim().Length < ChangeCourseStatusCommandValidator.MinRejectionReasonLength)
        {
            Notify(Text("Ctl_AdminCourses_RejectionReasonRequired"), ToastKind.Warning);
            // From the review page the admin comes back to it with the dialog open again, not to the list.
            return fromReview ? RedirectToAction(nameof(Review), new { id = courseId, reject = 1 }) : RedirectToAction(nameof(Index));
        }

        return await ChangeStatus(courseId, CourseStatus.Draft, reviewNotes, rowVersion, ct);
    }

    [HttpPost("/admin/courses/archive")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Archive([FromForm] Guid courseId, [FromForm] byte[]? rowVersion, CancellationToken ct)
        => ChangeStatus(courseId, CourseStatus.Archived, null, rowVersion, ct);

    [HttpPost("/admin/courses/change-status")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeStatus(
        [FromForm] Guid courseId,
        [FromForm] CourseStatus newStatus,
        [FromForm] string? reviewNotes,
        [FromForm] byte[]? rowVersion,
        CancellationToken ct)
    {
        // Quality gate + notes + version check + activity log + instructor notification, all inside ChangeCourseStatusCommand
        await sender.Send(new ChangeCourseStatusCommand(courseId, newStatus, reviewNotes, rowVersion), ct);

        Notify(Text("Ctl_AdminCourses_CourseStatusUpdatedTo", Text($"Status_{newStatus}")));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/courses/popular")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPopular([FromForm] Guid courseId, [FromForm] bool isPopular, CancellationToken ct)
    {
        await sender.Send(new SetCoursePopularCommand(courseId, isPopular), ct);
        Notify(Text(isPopular ? "Ctl_AdminCourses_Featured" : "Ctl_AdminCourses_Unfeatured"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/courses/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete([FromForm] Guid courseId, CancellationToken ct)
    {
        await sender.Send(new DeleteCourseCommand(courseId), ct);

        Notify(Text("Ctl_AdminCourses_CourseDeleted"));
        return RedirectToAction(nameof(Index));
    }
}
