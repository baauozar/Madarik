using System.ComponentModel.DataAnnotations;
using Madarik.Domain.Common;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Madarik.WebUI.Areas.Instructor.Models;

public sealed class InstructorProfileEditViewModel
{
    /// <summary>The profile's version when the form was opened: an admin's direct edit since then refuses the save.</summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>The pending change request's version when the form was opened (empty when nothing was pending): a save from
    /// another tab, or an admin decision, since then refuses the save.</summary>
    public byte[]? RequestRowVersion { get; set; }

    [Required, MaxLength(InstructorProfileLimits.FullNameMax)]
    public string FullNameEn { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.FullNameMax)]
    public string FullNameAr { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.TitleMax)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.TitleMax)]
    public string TitleAr { get; set; } = string.Empty;

    [Required, StringLength(InstructorProfileLimits.BioSummaryMax, MinimumLength = InstructorProfileLimits.BioSummaryMin)]
    public string BioSummaryEn { get; set; } = string.Empty;

    [Required, StringLength(InstructorProfileLimits.BioSummaryMax, MinimumLength = InstructorProfileLimits.BioSummaryMin)]
    public string BioSummaryAr { get; set; } = string.Empty;

    [Required, StringLength(InstructorProfileLimits.BioFullMax, MinimumLength = InstructorProfileLimits.BioFullMin)]
    public string BioFullEn { get; set; } = string.Empty;

    [Required, StringLength(InstructorProfileLimits.BioFullMax, MinimumLength = InstructorProfileLimits.BioFullMin)]
    public string BioFullAr { get; set; } = string.Empty;

    // Display only (never bound from a post): the review state the page explains above the form.

    /// <summary>When the pending proposal (shown in the fields) was sent; null when nothing is waiting.</summary>
    [BindNever]
    public DateTime? PendingSubmittedAtUtc { get; set; }

    /// <summary>The approved text public pages show while a proposal waits (null when nothing is waiting).</summary>
    [BindNever]
    public InstructorProfileText? LiveText { get; set; }

    /// <summary>The admin's reason when the last proposal was rejected and nothing is pending since.</summary>
    [BindNever]
    public string? LastRejectionReason { get; set; }

    [BindNever]
    public DateTime? LastRejectedAtUtc { get; set; }

    public bool HasPendingChange => PendingSubmittedAtUtc is not null;
}
