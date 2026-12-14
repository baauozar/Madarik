using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

/// <summary>
/// The staged copy of an instructor's own profile edit. The live <see cref="InstructorProfile"/> is not touched until an
/// admin approves; at most one Pending request per profile (filtered unique index). A save equal to the live text
/// withdraws the request with Remove() (soft delete), so the decided states are only Approved and Rejected.
/// </summary>
public sealed class InstructorProfileChangeRequest : AuditableEntity
{
    public Guid InstructorProfileId { get; private set; }
    public InstructorProfile? InstructorProfile { get; private set; }

    public string FullNameEn { get; private set; } = string.Empty;
    public string FullNameAr { get; private set; } = string.Empty;
    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string BioSummaryEn { get; private set; } = string.Empty;
    public string BioSummaryAr { get; private set; } = string.Empty;
    public string BioFullEn { get; private set; } = string.Empty;
    public string BioFullAr { get; private set; } = string.Empty;

    public ProfileChangeStatus Status { get; private set; } = ProfileChangeStatus.Pending;
    public DateTime SubmittedAtUtc { get; private set; }
    public string? RejectionReason { get; private set; }
    public string? ReviewedByUserId { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }

    private InstructorProfileChangeRequest() { }

    public InstructorProfileChangeRequest(Guid instructorProfileId, InstructorProfileText proposed, DateTime submittedAtUtc)
    {
        if (instructorProfileId == Guid.Empty)
            throw new ArgumentException("A change request needs its profile.", nameof(instructorProfileId));
        InstructorProfileId = instructorProfileId;
        SetText(proposed);
        SubmittedAtUtc = submittedAtUtc;
    }

    public InstructorProfileText ProposedText()
        => new(FullNameEn, FullNameAr, TitleEn, TitleAr, BioSummaryEn, BioSummaryAr, BioFullEn, BioFullAr);

    /// <summary>The instructor saved again before a decision: the pending proposal is replaced, and the queue order follows the new time.</summary>
    public void Resubmit(InstructorProfileText proposed, DateTime submittedAtUtc)
    {
        EnsurePending();
        SetText(proposed);
        SubmittedAtUtc = submittedAtUtc;
    }

    public void Approve(string adminUserId, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUserId);
        EnsurePending();
        Status = ProfileChangeStatus.Approved;
        RejectionReason = null;
        ReviewedByUserId = adminUserId;
        ReviewedAtUtc = nowUtc;
    }

    public void Reject(string adminUserId, string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        EnsurePending();
        Status = ProfileChangeStatus.Rejected;
        RejectionReason = reason.Trim();
        ReviewedByUserId = adminUserId;
        ReviewedAtUtc = nowUtc;
    }

    private void SetText(InstructorProfileText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        FullNameEn = text.FullNameEn;
        FullNameAr = text.FullNameAr;
        TitleEn = text.TitleEn;
        TitleAr = text.TitleAr;
        BioSummaryEn = text.BioSummaryEn;
        BioSummaryAr = text.BioSummaryAr;
        BioFullEn = text.BioFullEn;
        BioFullAr = text.BioFullAr;
    }

    private void EnsurePending()
    {
        if (Status != ProfileChangeStatus.Pending)
            throw new BusinessRuleException(
                "This profile change was already decided.",
                "اتُّخذ القرار في تعديل الملف هذا من قبل.");
    }
}
