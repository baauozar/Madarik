using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Dashboards.Queries.GetStudentDashboard;
using Madarik.Application.Features.Student;
using Madarik.Application.Features.StudyWeek;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed class DashboardController(ISender sender, ICurrentUser currentUser) : StudentBaseController
{
    [HttpGet("/student")]
    [HttpGet("/student/dashboard")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = await sender.Send(new GetStudentDashboardQuery(currentUser.UserId ?? string.Empty), ct);

        // Smart resume + latest final projects (GetStudentDashboardExtrasQuery)
        var extras = await sender.Send(new GetStudentDashboardExtrasQuery(), ct);
        if (extras.SmartResume is not null)
            ViewData["SmartResume"] = extras.SmartResume;
        ViewData["RecentSubmissions"] = extras.RecentSubmissions;
        ViewData["StudyWeek"] = await sender.Send(new GetMyStudyWeekQuery(), ct);
        var notes = await sender.Send(new GetMyNotesQuery(), ct);
        ViewData["LastNote"] = notes.OrderByDescending(n => n.CreatedAtUtc).FirstOrDefault();
        ViewData["TeachingApplication"] = await sender.Send(new GetMyTeachingApplicationQuery(), ct);

        return View(model);
    }

    /// <summary>The weekly study-day goal (3 to 7). A quiet save: no toast, the card shows the new goal.</summary>
    [HttpPost("/student/dashboard/weekly-goal")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> WeeklyGoal(int goalDays, CancellationToken ct)
    {
        if (goalDays is >= 3 and <= 7) await sender.Send(new SetWeeklyGoalCommand(goalDays), ct);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Re-applying to teach after the previous request was rejected.</summary>
    [HttpPost("/student/dashboard/instructor-application")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reapply(string titleEn, string? titleAr, string bioEn, string? bioAr, CancellationToken ct)
    {
        await sender.Send(new ReapplyToTeachCommand(titleEn ?? string.Empty, titleAr, bioEn ?? string.Empty, bioAr), ct);
        Notify(Text("Ctl_StudentDashboard_TeachingApplicationSent"));
        return RedirectToAction(nameof(Index));
    }
}
