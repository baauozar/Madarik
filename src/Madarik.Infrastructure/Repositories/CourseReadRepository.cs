using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace Madarik.Infrastructure.Repositories;

public sealed class CourseReadRepository(
    AppDbContext dbContext,
    HybridCache hybridCache) : ICourseReadRepository
{
    public async Task<IReadOnlyList<CourseCardDto>> GetPopularCoursesAsync(int count = 6, CancellationToken ct = default)
    {
        return await hybridCache.GetOrCreateAsync(
            $"courses:popular:{count}",
            async cancel => await dbContext.Courses
                .AsNoTracking()
                .Where(c => c.IsPopular && c.Status == CourseStatus.Published)
                .OrderByDescending(c => c.EnrolledStudentsCount)
                .Take(count)
                .Select(c => new CourseCardDto(
                    c.Id,
                    c.TitleEn,
                    c.TitleAr,
                    c.Slug,
                    c.Price,
                    c.ThumbnailUrl,
                    c.EnrolledStudentsCount,
                    c.ReviewsCount,
                    c.TotalDurationMinutes,
                    c.Category != null ? c.Category.NameEn : string.Empty,
                    c.Category != null ? c.Category.NameAr : string.Empty,
                    c.InstructorProfile != null ? c.InstructorProfile.FullNameEn : "Instructor",
                    c.InstructorProfile != null ? c.InstructorProfile.FullNameAr : "المدرّس",
                    c.InstructorProfile != null ? c.InstructorProfile.PhotoUrl : null)
                { SlugAr = c.SlugAr })
                .ToListAsync(cancel),
            tags: ["public", "courses"],
            cancellationToken: ct);
    }

    public async Task<IReadOnlyList<CourseCardDto>> GetByInstructorAsync(Guid instructorProfileId, CancellationToken ct = default)
    {
        return await hybridCache.GetOrCreateAsync(
            $"courses:instructor:{instructorProfileId}",
            async cancel => await dbContext.Courses
                .AsNoTracking()
                .Where(c => c.InstructorProfileId == instructorProfileId && c.Status == CourseStatus.Published)
                .OrderByDescending(c => c.EnrolledStudentsCount)
                .Take(12)
                .Select(c => new CourseCardDto(
                    c.Id, c.TitleEn, c.TitleAr, c.Slug, c.Price, c.ThumbnailUrl, c.EnrolledStudentsCount, c.ReviewsCount, c.TotalDurationMinutes,
                    c.Category != null ? c.Category.NameEn : string.Empty,
                    c.Category != null ? c.Category.NameAr : string.Empty,
                    c.InstructorProfile != null ? c.InstructorProfile.FullNameEn : "Instructor",
                    c.InstructorProfile != null ? c.InstructorProfile.FullNameAr : "المدرّس",
                    c.InstructorProfile != null ? c.InstructorProfile.PhotoUrl : null)
                { SlugAr = c.SlugAr })
                .ToListAsync(cancel),
            tags: ["public", "courses"],
            cancellationToken: ct);
    }

    public async Task<CoursesCatalogDto> GetCatalogPagedAsync(
        string? categorySlug,
        string? searchQuery,
        int page,
        int pageSize,
        CancellationToken ct = default,
        CatalogSort sort = CatalogSort.Newest,
        CatalogPrice price = CatalogPrice.Any)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var categories = await hybridCache.GetOrCreateAsync(
            "categories:public", // published courses only; the admin list counts all courses under its own key
            async cancel => await dbContext.Categories
                .AsNoTracking()
                .OrderBy(c => c.NameEn)
                .Select(c => new CategoryHierarchyDto(
                    c.Id,
                    c.NameEn,
                    c.NameAr,
                    c.Slug,
                    c.Courses.Count(course => course.Status == CourseStatus.Published),
                    Array.Empty<CategoryHierarchyDto>()))
                .ToListAsync(cancel),
            tags: ["public", "categories"],
            cancellationToken: ct);

        var query = dbContext.Courses
            .AsNoTracking()
            .Where(c => c.Status == CourseStatus.Published);

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var slug = categorySlug.Trim().ToLowerInvariant();
            query = query.Where(c => c.Category != null && c.Category.Slug == slug);
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var term = ArabicSearchNormalizer.Normalize(searchQuery);
            query = query.Where(c => c.SearchText.Contains(term));
        }

        query = price switch
        {
            CatalogPrice.Free => query.Where(c => c.Price == 0m),
            CatalogPrice.Paid => query.Where(c => c.Price > 0m),
            _ => query
        };

        var window = await query.CountPageAsync(page, pageSize, ct);

        // Every order ends on the id, so a page never repeats or skips a course between requests.
        var ordered = sort switch
        {
            CatalogSort.MostEnrolled => query.OrderByDescending(c => c.EnrolledStudentsCount).ThenByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id),
            CatalogSort.Shortest => query.OrderBy(c => c.TotalDurationMinutes).ThenByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id),
            _ => query.OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
        };

        var pagedCourses = await ordered
            .Page(window)
            .Select(c => new CourseCardDto(
                Id: c.Id,
                TitleEn: c.TitleEn,
                TitleAr: c.TitleAr,
                Slug: c.Slug,
                Price: c.Price,
                ThumbnailUrl: c.ThumbnailUrl,
                EnrolledStudentsCount: c.EnrolledStudentsCount,
                ReviewsCount: c.ReviewsCount,
                TotalDurationMinutes: c.TotalDurationMinutes,
                CategoryNameEn: c.Category != null ? c.Category.NameEn : string.Empty,
                CategoryNameAr: c.Category != null ? c.Category.NameAr : string.Empty,
                InstructorNameEn: c.InstructorProfile != null ? c.InstructorProfile.FullNameEn : "Instructor",
                InstructorNameAr: c.InstructorProfile != null ? c.InstructorProfile.FullNameAr : "المدرّس",
                InstructorAvatarUrl: c.InstructorProfile != null ? c.InstructorProfile.PhotoUrl : null)
            { SlugAr = c.SlugAr })
            .ToListAsync(ct);

        return new CoursesCatalogDto(
            Courses: pagedCourses,
            Categories: categories,
            ActiveCategorySlug: categorySlug,
            SearchQuery: searchQuery,
            CurrentPage: window.Page,
            TotalPages: window.TotalPages,
            TotalCoursesCount: window.Total)
        { Sort = sort, Price = price };
    }

    public async Task<CourseDetailsDto?> GetBySlugAsync(string slug, CancellationToken ct = default)
    {
        var trimmed = slug.Trim();
        var normalized = trimmed.ToLowerInvariant();
        // Should two courses ever share an address (a row older than the cross-column check in CourseTitleClash), the
        // English-link match wins every time, never whichever row the database returns first.
        var course = await dbContext.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .Where(c => c.Slug == normalized || c.SlugAr == trimmed)
            .OrderByDescending(c => c.Slug == normalized)
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync(ct);

        if (course is null)
            return null;

        var sections = course.Sections
            .OrderBy(s => s.DisplayOrder)
            .Select(s => new CourseSectionDto(
                s.Id,
                s.TitleEn,
                s.TitleAr,
                s.DisplayOrder,
                s.Lectures
                    .OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)
                    .Select(l => new CourseLectureDto(
                        l.Id,
                        l.TitleEn,
                        l.TitleAr,
                        l.DurationFormatted,
                        l.IsFreePreview,
                        l.DisplayOrder,
                        Attachments: null,
                        PreviewEmbedUrl: l.IsFreePreview ? ResolvePreviewUrl(l.VideoEmbedUrl ?? l.VideoUrl) : null))
                    .ToList()))
            .ToList();

        // Only the latest reviews for display, and the distribution and the average come from an aggregation in the database: the page used to load every review.
        var reviews = await dbContext.CourseReviews
            .AsNoTracking()
            .Where(r => r.CourseId == course.Id)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(ShownReviews)
            .Select(r => new CourseReviewDto(r.Id, r.ReviewerName, r.ReviewerAvatarUrl, r.Comment, r.Rating, r.CreatedAtUtc))
            .ToListAsync(ct);
        var perStar = await dbContext.CourseReviews
            .AsNoTracking()
            .Where(r => r.CourseId == course.Id)
            .GroupBy(r => r.Rating)
            .Select(g => new { Rating = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var ratingCounts = Enumerable.Range(1, 5)
            .Select(star => perStar.FirstOrDefault(p => p.Rating == star)?.Count ?? 0)
            .ToList();

        return new CourseDetailsDto(
            course.Id,
            course.TitleEn,
            course.TitleAr,
            course.Slug,
            course.DescriptionEn,
            course.DescriptionAr,
            course.Price,
            course.ThumbnailUrl,
            course.EnrolledStudentsCount,
            course.ReviewsCount,
            course.TotalDurationMinutes,
            course.PromoVideoEmbedUrl,
            course.Category?.NameEn ?? string.Empty,
            course.Category?.NameAr ?? string.Empty,
            course.Category?.Slug ?? "engineering",
            course.InstructorProfile?.Id ?? Guid.Empty,
            course.InstructorProfile?.FullNameEn ?? "Instructor",
            course.InstructorProfile?.FullNameAr ?? "المدرّس",
            course.InstructorProfile?.TitleEn ?? string.Empty,
            course.InstructorProfile?.TitleAr ?? string.Empty,
            course.InstructorProfile?.BioSummaryEn ?? "",
            course.InstructorProfile?.BioSummaryAr ?? "",
            course.InstructorProfile?.PhotoUrl,
            sections,
            reviews)
        {
            Status = course.Status,
            OwnerUserId = course.InstructorProfile?.ApplicationUserId,
            SlugAr = course.SlugAr,
            RatingCounts = ratingCounts
        };
    }

    /// <summary>The number of reviews shown on the course page.</summary>
    public const int ShownReviews = 20;

    /// <summary>
    /// Only allow-listed YouTube-nocookie / Vimeo links. A free-preview lesson without a valid video has no preview
    /// (the page shows it locked); it used to play an unrelated demo video presented as that lesson.
    /// </summary>
    private static string? ResolvePreviewUrl(string? url)
        => VideoEmbedAllowlist.TryNormalize(url, out var embed) ? embed : null;
}
