using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Instructors.Commands.CreateInstructor;
using Madarik.Application.Features.Instructors.Commands.DeleteInstructor;
using Madarik.Application.Features.Instructors.Commands.UpdateInstructor;
using Madarik.WebUI.Areas.Admin.Models;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin/Instructors/[action]/{id?}")]
public sealed class InstructorsController(ISender sender) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
        => View(nameof(Index), await sender.Send(new GetAdminInstructorsPageQuery(page), ct));

    [HttpPost]
    public async Task<IActionResult> Create(AdminCreateInstructorViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            // The list again with the dialog open, the typed values and an error under each field (a redirect lost them).
            ViewData[ReopenDialogKey] = NewInstructorDialog;
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(nameof(Index), await sender.Send(new GetAdminInstructorsPageQuery(), ct));
        }

        await sender.Send(new CreateInstructorCommand(
            model.FullNameEn,
            model.FullNameAr,
            model.TitleEn,
            model.TitleAr,
            model.BioSummaryEn,
            model.BioSummaryAr,
            model.BioSummaryEn,
            model.BioSummaryAr,
            model.PhotoUrl), ct);

        Notify(Text("Ctl_AdminInstructors_Created"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Update(
        Guid instructorId,
        AdminCreateInstructorViewModel model,
        byte[]? rowVersion,
        CancellationToken ct,
        int page = 1)
    {
        if (!ModelState.IsValid)
        {
            // The same page again with this instructor's form open, what was typed and the reasons (a redirect lost them).
            KeepRefusedRowEdit(instructorId);
            return View(nameof(Index), await sender.Send(new GetAdminInstructorsPageQuery(page), ct));
        }

        // Keep the existing full biography (do not replace it with the summary)
        var existing = await sender.Send(new GetInstructorFullBioQuery(instructorId), ct);
        if (existing is null)
            return NotFound();

        try
        {
            await sender.Send(new UpdateInstructorCommand(
            instructorId,
            model.FullNameEn,
            model.FullNameAr,
            model.TitleEn,
            model.TitleAr,
            model.BioSummaryEn,
            model.BioSummaryAr,
            string.IsNullOrWhiteSpace(existing.BioFullEn) ? model.BioSummaryEn : existing.BioFullEn,
            string.IsNullOrWhiteSpace(existing.BioFullAr) ? model.BioSummaryAr : existing.BioFullAr,
            model.PhotoUrl,   // empty keeps the current photo (an older outside link must not block the edit)
            rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            KeepRefusedRowEdit(instructorId, refused);
            return View(nameof(Index), await sender.Send(new GetAdminInstructorsPageQuery(page), ct));
        }

        Notify(Text("Ctl_AdminInstructors_Updated"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid instructorId, CancellationToken ct)
    {
        await sender.Send(new DeleteInstructorCommand(instructorId), ct);
        Notify(Text("Ctl_AdminInstructors_Removed"));
        return RedirectToAction(nameof(Index));
    }

    public const string ReopenDialogKey = "ReopenDialog";
    public const string NewInstructorDialog = "modalAdminNewInstructor";
}
