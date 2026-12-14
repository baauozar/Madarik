using Madarik.Application.Features.Instructors.DTOs;

using Madarik.Domain.Enums;

namespace Madarik.Application.Features.Courses.DTOs;

public sealed record CategoryHierarchyDto(
    Guid Id,
    string NameEn,
    string NameAr,
    string Slug,
    int CoursesCount,
    IReadOnlyList<CategoryHierarchyDto> Children)
{
    /// <summary>The row's version when read: the edit form sends it back, so saving an old version is rejected instead of overwriting a newer edit.</summary>
    public byte[]? RowVersion { get; init; }
}

public sealed record CourseCardDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string Slug,
    decimal Price,
    string ThumbnailUrl,
    int EnrolledStudentsCount,
    int ReviewsCount,
    int TotalDurationMinutes,
    string CategoryNameEn,
    string CategoryNameAr,
    string InstructorNameEn,
    string InstructorNameAr,
    string? InstructorAvatarUrl)
{
    /// <summary>Arabic address of the course page (/courses/{SlugAr}); empty means the English slug serves both.</summary>
    public string? SlugAr { get; init; }

    public string? InstructorPhotoUrl => InstructorAvatarUrl;
    public string FormattedTotalLength => $"{TotalDurationMinutes / 60}h {TotalDurationMinutes % 60}m";
}

public sealed record CourseAttachmentItemDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string FileUrl);

public sealed record CourseQuizQuestionItemDto(
    Guid Id,
    string QuestionTextEn,
    string QuestionTextAr,
    int CorrectOptionIndex)
{
    public string OptionA { get; init; } = string.Empty;
    public string OptionB { get; init; } = string.Empty;
    public string OptionC { get; init; } = string.Empty;
    public string OptionD { get; init; } = string.Empty;

    /// <summary>The row's version when read (the question edit form sends it back).</summary>
    public byte[]? RowVersion { get; init; }
}

/// <summary>A section quiz's own settings, for the instructor's quiz settings form.</summary>
public sealed record CourseQuizSettingsDto(Guid Id, string TitleEn, string TitleAr, int PassingScorePercentage, int? CooldownSeconds)
{
    public byte[]? RowVersion { get; init; }
}

public sealed record CourseLectureDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    bool IsFreePreview,
    int DisplayOrder,
    IReadOnlyList<CourseAttachmentItemDto>? Attachments = null,
    string? PreviewEmbedUrl = null)
{
    /// <summary>The preview link is sent only for free lessons (we do not leak paid content links to visitors).</summary>
    public bool CanPreview => IsFreePreview && !string.IsNullOrWhiteSpace(PreviewEmbedUrl);

    public IReadOnlyList<CourseAttachmentItemDto> SafeAttachments => Attachments ?? Array.Empty<CourseAttachmentItemDto>();

    /// <summary>The row's version when read (the lesson edit form sends it back).</summary>
    public byte[]? RowVersion { get; init; }
}

public sealed record CourseSectionDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    int DisplayOrder,
    IReadOnlyList<CourseLectureDto> Lectures,
    IReadOnlyList<CourseQuizQuestionItemDto>? QuizQuestions = null)
{
    public IReadOnlyList<CourseQuizQuestionItemDto> SafeQuizQuestions => QuizQuestions ?? Array.Empty<CourseQuizQuestionItemDto>();

    /// <summary>The row's version when read (the section edit form sends it back).</summary>
    public byte[]? RowVersion { get; init; }

    /// <summary>The section's quiz settings; null while it has no quiz.</summary>
    public CourseQuizSettingsDto? Quiz { get; init; }
}

public sealed record CourseReviewDto(
    Guid Id,
    string ReviewerName,
    string? ReviewerAvatarUrl,
    string Comment,
    int Rating,
    DateTime CreatedAtUtc)
{
    public CourseReviewDto(
        Guid id,
        string reviewerName,
        int rating,
        string comment,
        DateTime createdAtUtc)
        : this(id, reviewerName, null, comment, rating, createdAtUtc)
    {
    }

    public string StudentName => ReviewerName;
}

public sealed record CourseDetailsDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string Slug,
    string DescriptionEn,
    string DescriptionAr,
    decimal Price,
    string ThumbnailUrl,
    int EnrolledStudentsCount,
    int ReviewsCount,
    int TotalDurationMinutes,
    string PromoVideoEmbedUrl,
    string CategoryNameEn,
    string CategoryNameAr,
    string CategorySlug,
    Guid InstructorId,
    string InstructorNameEn,
    string InstructorNameAr,
    string InstructorTitleEn,
    string InstructorTitleAr,
    string InstructorBioEn,
    string InstructorBioAr,
    string? InstructorAvatarUrl,
    IReadOnlyList<CourseSectionDto> Sections,
    IReadOnlyList<CourseReviewDto> Reviews)
{
    public InstructorCardDto Instructor => new(
        InstructorId,
        InstructorNameEn,
        InstructorNameAr,
        InstructorTitleEn,
        InstructorTitleAr,
        InstructorBioEn,
        InstructorBioAr,
        InstructorBioEn,
        InstructorBioAr,
        InstructorAvatarUrl,
        AverageRating,
        1);

    public InstructorCardDto InstructorProfile => Instructor;
    public int TotalSectionsCount => Sections?.Count ?? 0;
    public int TotalLecturesCount => Sections?.Sum(s => s.Lectures?.Count ?? 0) ?? 0;
    public string FormattedTotalLength => $"{TotalDurationMinutes / 60}h {TotalDurationMinutes % 60}m";
    /// <summary>The course's status and owner: an unpublished course is previewed only by its owner and the admin (GetCourseDetailsQuery).</summary>
    public CourseStatus Status { get; init; } = CourseStatus.Published;
    public string? OwnerUserId { get; init; }
    /// <summary>The Arabic page link /courses/{SlugAr}, a bare address (canonical and hreflang); empty = Slug.</summary>
    public string? SlugAr { get; init; }

    /// <summary>Number of reviews per star (index 0 = one star), computed in the database; Reviews holds only the latest ones.</summary>
    public IReadOnlyList<int> RatingCounts { get; init; } = [];
    public int RatedReviewsCount => RatingCounts.Count > 0 ? RatingCounts.Sum() : Reviews?.Count ?? 0;
    public int RatingCount(int stars) => RatingCounts.Count >= stars && stars >= 1
        ? RatingCounts[stars - 1]
        : Reviews?.Count(r => r.Rating == stars) ?? 0;

    public decimal AverageRating => RatedReviewsCount > 0
        ? Math.Round((decimal)Enumerable.Range(1, 5).Sum(star => star * RatingCount(star)) / RatedReviewsCount, 2)
        : 5.0m;
    public string SeoMetaDescriptionEn => DescriptionEn;
    public string SeoMetaDescriptionAr => DescriptionAr;
}

public sealed record CoursesCatalogDto(
    IReadOnlyList<CourseCardDto> Courses,
    IReadOnlyList<CategoryHierarchyDto> Categories,
    string? ActiveCategorySlug,
    string? SearchQuery,
    int CurrentPage,
    int TotalPages,
    int TotalCoursesCount)
{
    public string? SelectedCategorySlug => ActiveCategorySlug;

    /// <summary>The order and price filter the page was built with (the catalogue controls show them as selected).</summary>
    public CatalogSort Sort { get; init; }
    public CatalogPrice Price { get; init; }
    public int TotalCount => TotalCoursesCount;
    public bool HasPreviousPage => CurrentPage > 1;
    public bool HasNextPage => CurrentPage < TotalPages;
}
