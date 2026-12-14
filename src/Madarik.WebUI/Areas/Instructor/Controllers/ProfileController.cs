using Madarik.Application.Features.Instructors.Profile;
using Madarik.WebUI.Areas.Instructor.Models;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class ProfileController(ISender sender) : InstructorBaseController
{
    [HttpGet("/instructor/profile")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        // A new instructor without a profile: an empty form; the first save creates the profile and a proposal for review
        var p = await sender.Send(new GetMyInstructorProfileQuery(), ct);
        if (p is null)
            return View(new InstructorProfileEditViewModel());

        // While a proposal waits, the form edits the proposal (a new save replaces it); the live text is shown beside it.
        var text = p.Pending?.Proposed ?? p.Live;
        return View(new InstructorProfileEditViewModel
        {
            FullNameEn = text.FullNameEn,
            FullNameAr = text.FullNameAr,
            TitleEn = text.TitleEn,
            TitleAr = text.TitleAr,
            BioSummaryEn = text.BioSummaryEn,
            BioSummaryAr = text.BioSummaryAr,
            BioFullEn = text.BioFullEn,
            BioFullAr = text.BioFullAr,
            RowVersion = p.RowVersion,
            RequestRowVersion = p.Pending?.RowVersion,
            PendingSubmittedAtUtc = p.Pending?.SubmittedAtUtc,
            LiveText = p.Pending is null ? null : p.Live,
            LastRejectionReason = p.LastRejection?.Reason,
            LastRejectedAtUtc = p.LastRejection?.ReviewedAtUtc
        });
    }

    [HttpPost("/instructor/profile")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(InstructorProfileEditViewModel input, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return View(input);

        var result = await sender.Send(new SaveMyInstructorProfileCommand(
            input.FullNameEn, input.FullNameAr,
            input.TitleEn, input.TitleAr,
            input.BioSummaryEn, input.BioSummaryAr,
            input.BioFullEn ?? string.Empty, input.BioFullAr ?? string.Empty,
            input.RowVersion,
            input.RequestRowVersion), ct);

        // No sign-in refresh here: these are the public instructor-profile names; the shell reads the account names
        // (PersonNameClaims), which only UpdateMyNameCommand changes.
        Notify(Text(result.Outcome switch
        {
            SaveMyInstructorProfileOutcome.Submitted => "Ctl_InstructorProfile_SentForReview",
            SaveMyInstructorProfileOutcome.Withdrawn => "Ctl_InstructorProfile_ChangesWithdrawn",
            SaveMyInstructorProfileOutcome.Created => "Ctl_InstructorProfile_Created",
            _ => "Ctl_InstructorProfile_NothingChanged"
        }));
        return RedirectToAction(nameof(Index));
    }
}
