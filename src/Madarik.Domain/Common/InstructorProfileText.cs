namespace Madarik.Domain.Common;

/// <summary>
/// The eight text fields of an instructor profile (names, titles, short and full bios in both languages), the part an
/// admin reviews before it is public. The photo and the rating are not part of it.
/// </summary>
public sealed record InstructorProfileText(
    string FullNameEn, string FullNameAr,
    string TitleEn, string TitleAr,
    string BioSummaryEn, string BioSummaryAr,
    string BioFullEn, string BioFullAr)
{
    /// <summary>Trimmed, with an empty full bio replaced by the short one (the profile page always has a full bio).</summary>
    public static InstructorProfileText FromForm(
        string fullNameEn, string fullNameAr,
        string titleEn, string titleAr,
        string bioSummaryEn, string bioSummaryAr,
        string? bioFullEn, string? bioFullAr)
        => new(
            fullNameEn.Trim(), fullNameAr.Trim(),
            titleEn.Trim(), titleAr.Trim(),
            bioSummaryEn.Trim(), bioSummaryAr.Trim(),
            string.IsNullOrWhiteSpace(bioFullEn) ? bioSummaryEn.Trim() : bioFullEn.Trim(),
            string.IsNullOrWhiteSpace(bioFullAr) ? bioSummaryAr.Trim() : bioFullAr.Trim());
}

/// <summary>
/// The neutral text of a profile nobody has written yet (created by a role assignment, or before the instructor's first
/// proposal is approved). It never names the person: an account's email must not become public text.
/// </summary>
public static class InstructorProfileDefaults
{
    public const string NameEn = "Instructor";
    public const string NameAr = "مدرّس";
    public const string TitleEn = "Instructor";
    public const string TitleAr = "مدرّس";
    public const string BioEn = "Instructor at Madarik.";
    public const string BioAr = "مدرّس في مَدارِك.";

    public static readonly InstructorProfileText Text = new(NameEn, NameAr, TitleEn, TitleAr, BioEn, BioAr, BioEn, BioAr);
}
