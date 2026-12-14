using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.WebUI.Helpers;

namespace Madarik.WebUI.Models.Courses;

/// <summary>
/// A course's details form: the instructor's create and edit pages and the admin's "Edit details" page post the same
/// fields to the same commands. No owner, address or "Popular" field: those are never sent from here.
/// </summary>
public sealed class CourseDetailsFormViewModel
{
    public Guid CourseId { get; set; }

    public Guid? Id
    {
        get => CourseId == Guid.Empty ? null : CourseId;
        set => CourseId = value ?? Guid.Empty;
    }

    /// <summary>The row version when the edit form was opened (base64 in a hidden field).</summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>A published course edited by an instructor: saving sends it back to review and hides it from the catalog, so the form warns before saving.</summary>
    public bool SavingReturnsToReview { get; set; }

    [Required, StringLength(180, MinimumLength = 5)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, StringLength(180, MinimumLength = 5)]
    public string TitleAr { get; set; } = string.Empty;

    [Required, StringLength(4000, MinimumLength = 20)]
    public string DescriptionEn { get; set; } = string.Empty;

    [Required, StringLength(4000, MinimumLength = 20)]
    public string DescriptionAr { get; set; } = string.Empty;

    // No invented starting values: the instructor sets the price, the length and the promo link themselves.
    [Required, Range(0, 10000)]
    public decimal? Price { get; set; }

    public string ThumbnailUrl { get; set; } = "/img/courses/course-placeholder-1.svg";

    public string ExistingThumbnailUrl
    {
        get => ThumbnailUrl;
        set => ThumbnailUrl = value;
    }

    public IFormFile? ThumbnailFile { get; set; }

    [Required, StringLength(500)]
    public string PromoVideoEmbedUrl { get; set; } = string.Empty;

    [RequiredId]
    public Guid CategoryId { get; set; }

    /// <summary>Lessons unlock in order.</summary>
    public bool SequentialLectures { get; set; }

    /// <summary>The course has a final project with a description in both languages.</summary>
    public bool CapstoneEnabled { get; set; }

    [StringLength(2000)]
    public string? CapstoneBriefEn { get; set; }

    [StringLength(2000)]
    public string? CapstoneBriefAr { get; set; }

    public IReadOnlyList<CategoryHierarchyDto> AvailableCategories { get; set; } = Array.Empty<CategoryHierarchyDto>();

    /// <summary>The edit form of a stored course, from either area's query.</summary>
    public static CourseDetailsFormViewModel FromDto(ICourseDetailsFields course, IReadOnlyList<CategoryHierarchyDto> categories) => new()
    {
        CourseId = course.Id,
        TitleEn = course.TitleEn,
        TitleAr = course.TitleAr,
        DescriptionEn = course.DescriptionEn,
        DescriptionAr = course.DescriptionAr,
        Price = course.Price,
        ThumbnailUrl = course.ThumbnailUrl,
        PromoVideoEmbedUrl = course.PromoVideoEmbedUrl,
        CategoryId = course.CategoryId,
        RowVersion = course.RowVersion,
        SequentialLectures = course.SequentialLectures,
        CapstoneEnabled = course.CapstoneEnabled,
        CapstoneBriefEn = course.CapstoneBriefEn,
        CapstoneBriefAr = course.CapstoneBriefAr,
        AvailableCategories = categories
    };
}
