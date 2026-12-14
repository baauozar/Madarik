using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard;
using Madarik.Application.Features.Instructors.Announcements;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed record InstructorAnnouncementsPageViewModel(
    IReadOnlyList<CourseWithCurriculumDto> MyCourses,
    IReadOnlyList<CourseAnnouncementItemDto> Announcements);

public sealed class AnnouncementsController(ISender sender, ICurrentUser currentUser) : InstructorBaseController
{

    [HttpGet("/instructor/announcements")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var dashboard = await sender.Send(new GetInstructorDashboardQuery(currentUser.UserId ?? string.Empty), ct);
        var items = await sender.Send(new GetInstructorAnnouncementsQuery(), ct);
        return View(nameof(Index), new InstructorAnnouncementsPageViewModel(dashboard.MyCourses, items));
    }

    [HttpPost("/instructor/announcements/create")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Guid courseId, string title, string content, bool isPinned = false, CancellationToken ct = default)
    {
        try
        {
            // Validation (title/body required) and ownership are inside CreateCourseAnnouncementCommand
            await sender.Send(new CreateCourseAnnouncementCommand(courseId, title ?? "", content ?? "", isPinned), ct);
        }
        catch (ValidationException refused)
        {
            // The announcement stays typed with the reason under its field (a redirect dropped up to 2,000 characters).
            KeepRefusedForm(refused);
            return await Index(ct);
        }

        Notify(Text("Ctl_InstructorAnnouncements_CourseAnnouncementPublishedAndEnrolledStudents"));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/instructor/announcements/{announcementId:guid}/edit")]
    public async Task<IActionResult> Edit(Guid announcementId, CancellationToken ct)
        => View(nameof(Edit), await sender.Send(new GetCourseAnnouncementForEditQuery(announcementId), ct));

    [HttpPost("/instructor/announcements/update")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(Guid announcementId, string title, string content, bool isPinned, byte[]? rowVersion, CancellationToken ct)
    {
        try
        {
            await sender.Send(new UpdateCourseAnnouncementCommand(announcementId, title ?? "", content ?? "", isPinned, rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            // The page opens again with what was typed and the reason under its field.
            KeepRefusedForm(refused);
            var current = await sender.Send(new GetCourseAnnouncementForEditQuery(announcementId), ct);
            return View(nameof(Edit), current with { Title = title ?? "", Content = content ?? "", IsPinned = isPinned, RowVersion = rowVersion });
        }

        Notify(Text("Ctl_InstructorAnnouncements_AnnouncementSaved"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/instructor/announcements/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid announcementId, CancellationToken ct)
    {
        await sender.Send(new DeleteCourseAnnouncementCommand(announcementId), ct);
        Notify(Text("Ctl_InstructorAnnouncements_AnnouncementRemoved"));
        return RedirectToAction(nameof(Index));
    }
}
