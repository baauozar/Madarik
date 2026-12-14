namespace Madarik.Application.Features.Courses.DTOs;

/// <summary>
/// The fields of a course's details form, read by the instructor's edit page and the admin's "Edit details" page alike
/// (one view model filled by one mapper).
/// </summary>
public interface ICourseDetailsFields
{
    Guid Id { get; }
    string TitleEn { get; }
    string TitleAr { get; }
    string DescriptionEn { get; }
    string DescriptionAr { get; }
    decimal Price { get; }
    string ThumbnailUrl { get; }
    string PromoVideoEmbedUrl { get; }
    Guid CategoryId { get; }
    bool SequentialLectures { get; }
    bool CapstoneEnabled { get; }
    string? CapstoneBriefEn { get; }
    string? CapstoneBriefAr { get; }
    /// <summary>The form token the save posts back (the course's EditVersion).</summary>
    byte[]? RowVersion { get; }
}
