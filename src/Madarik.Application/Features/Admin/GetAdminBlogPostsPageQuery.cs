using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Blog.DTOs;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record GetAdminBlogPostsPageQuery(int Page = 1, int PageSize = 20) : IQuery<PagedResultDto<BlogPostSummaryDto>>;

public sealed class GetAdminBlogPostsPageQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminBlogPostsPageQuery, PagedResultDto<BlogPostSummaryDto>>
{
    public async ValueTask<PagedResultDto<BlogPostSummaryDto>> Handle(GetAdminBlogPostsPageQuery request, CancellationToken ct)
    {
        var query = dbContext.BlogPosts.AsNoTracking();
        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await query.CountPageAsync(requested, size, ct);

        var items = await query
            .OrderByDescending(b => b.PublishedAtUtc).ThenBy(b => b.Id)
            .Page(window)
            .Select(b => new BlogPostSummaryDto(
                b.Id, b.TitleEn, b.TitleAr, b.Slug, b.ExcerptEn, b.ExcerptAr,
                b.CoverImageUrl, b.AuthorName, b.PublishedAtUtc, b.Comments.Count(c => c.IsApproved))
            { AuthorNameAr = b.AuthorNameAr })
            .ToListAsync(ct);

        return new PagedResultDto<BlogPostSummaryDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}
