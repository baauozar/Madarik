using Madarik.Application.Features.Blog.DTOs;

namespace Madarik.Application.Common.Interfaces
{
    public interface IBlogReadRepository
    {
        Task<IReadOnlyList<BlogPostSummaryDto>> GetLatestPostsAsync(int count, CancellationToken ct = default);
        /// <summary>One page of the public journal, newest first (it used to load every article at once).</summary>
        Task<PagedResultDto<BlogPostSummaryDto>> GetPostsPageAsync(string? searchQuery, int page, int pageSize, CancellationToken ct = default);
        Task<BlogPostDetailsDto?> GetPostBySlugAsync(string slug, CancellationToken ct = default);
    }
}
