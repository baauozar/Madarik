namespace Madarik.Application.Features.Instructors.DTOs
{
    public sealed record InstructorCardDto(
    Guid Id,
    string FullNameEn,
    string FullNameAr,
    string TitleEn,
    string TitleAr,
    string BioSummaryEn,
    string BioSummaryAr,
    string BioFullEn,
    string BioFullAr,
    string? PhotoUrl,
    decimal AverageRating,
    int AvailableCoursesCount)
    {
        /// <summary>The row's version when read: the edit form sends it back, so saving an old version is rejected instead of overwriting a newer edit.</summary>
        public byte[]? RowVersion { get; init; }
    }
}
