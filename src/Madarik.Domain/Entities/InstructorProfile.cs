using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class InstructorProfile : AuditableEntity, IEditVersioned
{
    public Guid EditVersion { get; set; }

    public string FullNameEn { get; private set; } = string.Empty;
    public string FullNameAr { get; private set; } = string.Empty;
    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string BioSummaryEn { get; private set; } = string.Empty;
    public string BioSummaryAr { get; private set; } = string.Empty;
    public string BioFullEn { get; private set; } = string.Empty;
    public string BioFullAr { get; private set; } = string.Empty;
    /// <summary>null = no photo; the page shows the initial-letter avatar (AvatarTagHelper).</summary>
    public string? PhotoUrl { get; private set; }
    [DenormalizedCounter] public decimal AverageRating { get; private set; }   // 0 until the first review (it started at 5.0 / 4.9)
    public string? ApplicationUserId { get; private set; }

    public ICollection<Course> Courses { get; private set; } = [];

    private InstructorProfile() { }

    // Supports passing applicationUserId as parameter number 10 (ApproveInstructorApplicationCommand and CreateInstructorCommand)
    public InstructorProfile(
        string fullNameEn,
        string fullNameAr,
        string titleEn,
        string titleAr,
        string bioSummaryEn,
        string bioSummaryAr,
        string bioFullEn,
        string bioFullAr,
        string? photoUrl,
        string? applicationUserId = null,
        decimal averageRating = 0m)
    {
        FullNameEn = fullNameEn;
        FullNameAr = fullNameAr;
        TitleEn = titleEn;
        TitleAr = titleAr;
        BioSummaryEn = bioSummaryEn;
        BioSummaryAr = bioSummaryAr;
        BioFullEn = bioFullEn;
        BioFullAr = bioFullAr;
        PhotoUrl = string.IsNullOrWhiteSpace(photoUrl) ? null : photoUrl;
        ApplicationUserId = applicationUserId;
        AverageRating = averageRating;
    }

    /// <summary>
    /// Gives a profile without an account to an instructor account (the Development demo seed, when the demo instructor
    /// account is created after the catalogue). A profile that already belongs to another account is never moved.
    /// </summary>
    public void AssignToAccount(string applicationUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationUserId);
        if (ApplicationUserId is not null && ApplicationUserId != applicationUserId)
            throw new BusinessRuleException(
                "This instructor profile already belongs to another account.",
                "ملف المدرّس هذا مرتبط بحساب آخر.");
        ApplicationUserId = applicationUserId;
    }

    /// <summary>The average of the ratings of all the instructor's courses (1..5), recalculated after every review.</summary>
    public void UpdateAverageRating(decimal averageRating)
        => AverageRating = Math.Round(Math.Clamp(averageRating, 0m, 5m), 2);

    // Supports passing averageRating as parameter number 10 (an extra overload)
    public InstructorProfile(
        string fullNameEn,
        string fullNameAr,
        string titleEn,
        string titleAr,
        string bioSummaryEn,
        string bioSummaryAr,
        string bioFullEn,
        string bioFullAr,
        string? photoUrl,
        decimal averageRating,
        string? applicationUserId = null)
        : this(fullNameEn, fullNameAr, titleEn, titleAr, bioSummaryEn, bioSummaryAr, bioFullEn, bioFullAr, photoUrl, applicationUserId, averageRating)
    {
    }

    /// <summary>The live, approved text (what public pages show).</summary>
    public InstructorProfileText CurrentText()
        => new(FullNameEn, FullNameAr, TitleEn, TitleAr, BioSummaryEn, BioSummaryAr, BioFullEn, BioFullAr);

    /// <summary>
    /// Writes the public text. Only an admin path calls it (the approval of a change request, the admin's own edit, the
    /// seed); an instructor's save goes to <see cref="InstructorProfileChangeRequest"/> (convention test). A null or blank
    /// photo keeps the current one.
    /// </summary>
    public void UpdateProfile(
        string fullNameEn,
        string fullNameAr,
        string titleEn,
        string titleAr,
        string bioSummaryEn,
        string bioSummaryAr,
        string bioFullEn,
        string bioFullAr,
        string? photoUrl = null)
    {
        FullNameEn = fullNameEn;
        FullNameAr = fullNameAr;
        TitleEn = titleEn;
        TitleAr = titleAr;
        BioSummaryEn = bioSummaryEn;
        BioSummaryAr = bioSummaryAr;
        BioFullEn = bioFullEn;
        BioFullAr = bioFullAr;
        if (!string.IsNullOrWhiteSpace(photoUrl))
        {
            PhotoUrl = photoUrl;
        }
    }
}
