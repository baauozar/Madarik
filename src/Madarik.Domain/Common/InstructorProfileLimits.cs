namespace Madarik.Domain.Common;

/// <summary>
/// The limits of an instructor profile, shared by the admin's and the instructor's own forms, their validators and the
/// columns: the two forms edit the same row, and different limits (140 vs 150, 500 vs 1000) left a profile the admin saved
/// that its instructor could not save again.
/// </summary>
public static class InstructorProfileLimits
{
    public const int FullNameMax = 120;
    public const int TitleMax = 150;
    public const int BioSummaryMin = 10;
    public const int BioSummaryMax = 1000;
    public const int BioFullMin = 20;
    public const int BioFullMax = 4000;

    /// <summary>The admin's reason when rejecting a proposed profile change: the validator and the column.</summary>
    public const int RejectionReasonMax = 1000;
}
