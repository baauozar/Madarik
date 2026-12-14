using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Models;
using Madarik.Application.Features.Courses.Commands.CreateCourse;
using Madarik.Application.Features.Courses.Commands.DeleteCourse;
using Madarik.Application.Features.Courses.Commands.SubmitForReview;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard;
using Madarik.Application.Features.Instructors.Queries.GetInstructorCourseForEdit;
using Madarik.Domain.Enums;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Courses;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class CoursesController(
    ISender sender,
    ICurrentUser currentUser) : InstructorBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);
        return View(dashboard);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);
        if (!dashboard.HasProfile)
            return NoProfileToOwnACourse();

        return View(new CourseDetailsFormViewModel
        {
            AvailableCategories = dashboard.AvailableCategories
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("forms")]   // an image upload re-encodes on the server; the 6 MB body limit of Kestrel and the form applies
    public async Task<IActionResult> Create(CourseDetailsFormViewModel model, CancellationToken ct)
    {
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);
        if (!dashboard.HasProfile)
            return NoProfileToOwnACourse();

        if (!ModelState.IsValid)
        {
            model.AvailableCategories = dashboard.AvailableCategories;
            return View(model);
        }

        await using var stream = model.ThumbnailFile?.OpenReadStream();
        var upload = model.ThumbnailFile is { Length: > 0 } && stream is not null
            ? new FileUpload(stream, model.ThumbnailFile.FileName, model.ThumbnailFile.Length, model.ThumbnailFile.ContentType)
            : null;

        // S2 & N8: InstructorProfileId is derived strictly from ICurrentUser inside CreateCourseCommandHandler; Status defaults to Draft
        var courseId = await sender.Send(new CreateCourseCommand
        {
            TitleEn = model.TitleEn,
            TitleAr = model.TitleAr,
            DescriptionEn = model.DescriptionEn,
            DescriptionAr = model.DescriptionAr,
            Price = model.Price!.Value,   // [Required]: ModelState was checked above
            ThumbnailUpload = upload,
            FallbackThumbnailUrl = model.ThumbnailUrl,
            PromoVideoEmbedUrl = model.PromoVideoEmbedUrl,
            CategoryId = model.CategoryId,
            IsPopular = false // "Featured" is set by the admin only
        }, ct);

        Notify(Text("Ctl_InstructorCourses_DraftCreated"));
        return RedirectToAction("Index", "Curriculum", new { courseId });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var course = await sender.Send(new GetInstructorCourseForEditQuery(id), ct);
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);

        var form = CourseDetailsFormViewModel.FromDto(course, dashboard.AvailableCategories);
        form.SavingReturnsToReview = course.Status == CourseStatus.Published && !currentUser.IsAdmin;
        return View(form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("forms")]   // an image upload re-encodes on the server; the 6 MB body limit of Kestrel and the form applies
    public async Task<IActionResult> Edit(Guid id, CourseDetailsFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);
            model.CourseId = id;
            model.AvailableCategories = dashboard.AvailableCategories;
            return View(model);
        }

        await using var stream = model.ThumbnailFile?.OpenReadStream();
        var upload = model.ThumbnailFile is { Length: > 0 } && stream is not null
            ? new FileUpload(stream, model.ThumbnailFile.FileName, model.ThumbnailFile.Length, model.ThumbnailFile.ContentType)
            : null;

        await sender.Send(new UpdateCourseCommand(
            id,
            model.TitleEn,
            model.TitleAr,
            null, // the instructor form has no link field: the course keeps its published address
            model.DescriptionEn,
            model.DescriptionAr,
            model.Price!.Value,
            model.ThumbnailUrl,
            model.PromoVideoEmbedUrl,
            model.CategoryId,
            ThumbnailUpload: upload,
            RowVersion: model.RowVersion,
            SequentialLectures: model.SequentialLectures,
            CapstoneEnabled: model.CapstoneEnabled,
            CapstoneBriefEn: model.CapstoneBriefEn,
            CapstoneBriefAr: model.CapstoneBriefAr), ct);

        Notify(Text("Ctl_InstructorCourses_Updated"));
        return RedirectToAction(nameof(Index), new { area = "Instructor" });
    }

    [HttpPost("/instructor/courses/submit-for-review")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitForReview(Guid courseId, CancellationToken ct)
    {
        // Quality gate + ownership + admin notification (email and real-time) inside SubmitCourseForReviewCommand
        await sender.Send(new SubmitCourseForReviewCommand(courseId), ct);

        Notify(Text("Ctl_InstructorCourses_CourseSubmittedToAcademicAdministrationFor"));
        return RedirectToAction(nameof(Index), new { area = "Instructor" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid courseId, CancellationToken ct)
    {
        await sender.Send(new DeleteCourseCommand(courseId), ct);
        Notify(Text("Ctl_InstructorCourses_Deleted"));
        return RedirectToAction(nameof(Index), new { area = "Instructor" });
    }

    // An account with the Instructor role but no InstructorProfile (an admin) has no profile to own the course; the
    // handler would answer 404. Admins create courses for an instructor from the admin area instead.
    private RedirectToActionResult NoProfileToOwnACourse()
    {
        Notify(Text("Notice_NoPermission"), ToastKind.Warning);
        return RedirectToAction(nameof(DashboardController.Index), "Dashboard", new { area = "Instructor" });
    }
}
