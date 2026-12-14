using Madarik.Application.Features.Courses.DTOs;

namespace Madarik.Application.Common.Interfaces
{
    public interface ICourseReadRepository
    {
        Task<IReadOnlyList<CourseCardDto>> GetPopularCoursesAsync(int count, CancellationToken ct = default);
        Task<CoursesCatalogDto> GetCatalogPagedAsync(string? categorySlug, string? searchQuery, int page, int pageSize, CancellationToken ct = default,
            CatalogSort sort = CatalogSort.Newest, CatalogPrice price = CatalogPrice.Any);
        Task<IReadOnlyList<CourseCardDto>> GetByInstructorAsync(Guid instructorProfileId, CancellationToken ct = default);
        Task<CourseDetailsDto?> GetBySlugAsync(string slug, CancellationToken ct = default);
    }
}
