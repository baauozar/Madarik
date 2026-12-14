using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class InstructorApplication : AuditableEntity, IErasablePersonalData
{
    public string ApplicantUserId { get; private set; } = string.Empty;
    public string FullNameEn { get; private set; } = string.Empty;
    public string FullNameAr { get; private set; } = string.Empty;
    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string BioEn { get; private set; } = string.Empty;
    public string BioAr { get; private set; } = string.Empty;
    public InstructorApplicationStatus Status { get; private set; } = InstructorApplicationStatus.Pending;
    public string? RejectionReason { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }
    public string? ReviewedByUserId { get; private set; }

    private InstructorApplication() { }

    public InstructorApplication(
        string applicantUserId,
        string fullNameEn,
        string fullNameAr,
        string titleEn,
        string titleAr,
        string bioEn,
        string bioAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicantUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullNameAr);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleAr);
        ArgumentException.ThrowIfNullOrWhiteSpace(bioEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(bioAr);

        ApplicantUserId = applicantUserId.Trim();
        FullNameEn = fullNameEn.Trim();
        FullNameAr = fullNameAr.Trim();
        TitleEn = titleEn.Trim();
        TitleAr = titleAr.Trim();
        BioEn = bioEn.Trim();
        BioAr = bioAr.Trim();
        Status = InstructorApplicationStatus.Pending;
    }

    /// <summary>The decision is made once on a pending application; a rejected applicant submits a new application instead of the old one being accepted.</summary>
    public void Approve(string adminUserId, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUserId);
        EnsurePending();
        Status = InstructorApplicationStatus.Approved;
        RejectionReason = null;
        ReviewedByUserId = adminUserId.Trim();
        ReviewedAtUtc = nowUtc;
    }

    public void Reject(string adminUserId, string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        EnsurePending();
        Status = InstructorApplicationStatus.Rejected;
        RejectionReason = reason.Trim();
        ReviewedByUserId = adminUserId.Trim();
        ReviewedAtUtc = nowUtc;
    }

    private void EnsurePending()
    {
        if (Status != InstructorApplicationStatus.Pending)
            throw new BusinessRuleException(
                "This application was already decided.",
                "اتُّخذ القرار في هذا الطلب من قبل.");
    }

    public void ErasePersonalData(string tombstoneUserId)
    {
        ApplicantUserId = tombstoneUserId;
        FullNameEn = ErasedPerson.NameEn;
        FullNameAr = ErasedPerson.NameAr;
        TitleEn = string.Empty;
        TitleAr = string.Empty;
        BioEn = string.Empty;
        BioAr = string.Empty;
        RejectionReason = null;
        MarkDeleted();
    }
}
