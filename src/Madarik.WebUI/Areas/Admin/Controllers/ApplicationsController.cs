using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Instructors.Commands.ApproveApplication;
using Madarik.Application.Features.Instructors.Commands.RejectApplication;
using Madarik.Domain.Enums;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;


[Route("admin/Applications/[action]/{id?}")]
public sealed class ApplicationsController(
    ISender sender) : AdminBaseController
{
    private const int PageSize = 10;

    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] InstructorApplicationStatus? status,
        [FromQuery] int page = 1,
        CancellationToken ct = default)
    {
        var result = await sender.Send(new GetInstructorApplicationsPageQuery(status, Math.Max(1, page), PageSize), ct);

        return View(new AdminApplicationsPageViewModel
        {
            Items = result.Items,
            FilterStatus = status,
            CurrentPage = result.Page,
            TotalPages = result.TotalPages
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(Guid applicationId, CancellationToken ct)
    {
        await sender.Send(new ApproveInstructorApplicationCommand(applicationId), ct);
        Notify(Text("Ctl_AdminApplications_Approved"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(RejectApplicationFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            Notify(Text("Ctl_AdminApplications_RejectionReasonRequired"), ToastKind.Warning);
            return RedirectToAction(nameof(Index));
        }

        await sender.Send(new RejectInstructorApplicationCommand(model.ApplicationId, model.Reason), ct);
        Notify(Text("Ctl_AdminApplications_Rejected"));
        return RedirectToAction(nameof(Index));
    }
}
