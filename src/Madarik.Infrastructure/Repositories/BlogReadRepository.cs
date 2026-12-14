using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Blog.DTOs;
using Madarik.Application.Features.Dashboards.DTOs;
using Madarik.Domain.Common;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Repositories
{
    public sealed class BlogReadRepository(AppDbContext dbContext) : IBlogReadRepository
    {
        public async Task<IReadOnlyList<BlogPostSummaryDto>> GetLatestPostsAsync(int count, CancellationToken ct = default)
        {
            return await dbContext.BlogPosts
                .AsNoTracking()
                .OrderByDescending(b => b.PublishedAtUtc).ThenBy(b => b.Id)
                .Take(count)
                .Select(b => new BlogPostSummaryDto(
                    b.Id,
                    b.TitleEn,
                    b.TitleAr,
                    b.Slug,
                    b.ExcerptEn,
                    b.ExcerptAr,
                    b.CoverImageUrl,
                    b.AuthorName,
                    b.PublishedAtUtc,
                    b.Comments.Count(c => c.IsApproved))
                { AuthorNameAr = b.AuthorNameAr })
                .ToListAsync(ct);
        }

        public async Task<PagedResultDto<BlogPostSummaryDto>> GetPostsPageAsync(string? searchQuery, int page, int pageSize, CancellationToken ct = default)
        {
            var query = dbContext.BlogPosts.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                var q = ArabicSearchNormalizer.Normalize(searchQuery);
                query = query.Where(b => b.SearchText.Contains(q));
            }

            var window = await query.CountPageAsync(page, pageSize, ct);
            var items = await query
                .OrderByDescending(b => b.PublishedAtUtc).ThenBy(b => b.Id)
                .Page(window)
                .Select(b => new BlogPostSummaryDto(
                    b.Id,
                    b.TitleEn,
                    b.TitleAr,
                    b.Slug,
                    b.ExcerptEn,
                    b.ExcerptAr,
                    b.CoverImageUrl,
                    b.AuthorName,
                    b.PublishedAtUtc,
                    b.Comments.Count(c => c.IsApproved))
                { AuthorNameAr = b.AuthorNameAr })
                .ToListAsync(ct);
            return new PagedResultDto<BlogPostSummaryDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
        }

        public async Task<BlogPostDetailsDto?> GetPostBySlugAsync(string slug, CancellationToken ct = default)
        {
            var normalizedSlug = slug.Trim().ToLowerInvariant();
            var post = await dbContext.BlogPosts
                .AsNoTracking()
                .AsSplitQuery()
                .Include(b => b.Comments.Where(c => c.IsApproved)) // an unapproved comment does not show to visitors, nor do the replies under it
                .FirstOrDefaultAsync(b => b.Slug == normalizedSlug, ct);

            if (post is null) return null;

            var allComments = post.Comments.OrderBy(c => c.CreatedAtUtc).ToList();

            IReadOnlyList<BlogCommentDto> BuildCommentTree(Guid? parentId)
            {
                return allComments
                    .Where(c => c.ParentCommentId == parentId)
                    .Select(c => new BlogCommentDto(
                        c.Id,
                        c.ParentCommentId,
                        c.AuthorName,
                        c.AvatarUrl,
                        c.IsHiddenByModerator ? string.Empty : c.Message,
                        c.CreatedAtUtc,
                        BuildCommentTree(c.Id))
                    { IsHiddenByModerator = c.IsHiddenByModerator })
                    .ToList();
            }

            return new BlogPostDetailsDto(
                post.Id,
                post.TitleEn,
                post.TitleAr,
                post.Slug,
                post.ContentHtmlEn,
                post.ContentHtmlAr,
                post.CoverImageUrl,
                post.AuthorName,
                post.AuthorAvatarUrl,
                post.AuthorBioEn,
                post.AuthorBioAr,
                post.PublishedAtUtc,
                BuildCommentTree(null))
            { AuthorNameAr = post.AuthorNameAr, ExcerptEn = post.ExcerptEn, ExcerptAr = post.ExcerptAr };
        }
    }
}
