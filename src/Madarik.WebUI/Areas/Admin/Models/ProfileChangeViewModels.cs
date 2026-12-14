using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.WebUI.Helpers;

namespace Madarik.WebUI.Areas.Admin.Models;

/// <summary>The queue of instructor profile changes waiting for a decision (oldest first).</summary>
public sealed class AdminProfileChangesPageViewModel
{
    public IReadOnlyList<PendingProfileChangeItemDto> Items { get; init; } = [];
    public int CurrentPage { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public int TotalCount { get; init; }
}

/// <summary>The side-by-side review page; <see cref="OpenReject"/> reopens the reject dialog after a refused reason.</summary>
public sealed class AdminProfileChangeReviewViewModel
{
    public required ProfileChangeForReviewDto Change { get; init; }
    public bool OpenReject { get; init; }
}

/// <summary>The reject dialog's post: the reason the instructor reads, and the request's version from the review page.</summary>
public sealed class RejectProfileChangeFormViewModel
{
    [RequiredId]
    public Guid RequestId { get; set; }

    [Required(ErrorMessage = "Val_Required")]
    [MinLength(RejectInstructorProfileChangeCommandValidator.MinReasonLength)]
    [MaxLength(RejectInstructorProfileChangeCommandValidator.MaxReasonLength)]
    public string Reason { get; set; } = string.Empty;

    public byte[]? RequestRowVersion { get; set; }
}
