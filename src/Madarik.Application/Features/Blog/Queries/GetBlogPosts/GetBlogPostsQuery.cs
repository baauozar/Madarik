using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Blog.DTOs;
using Mediator;

namespace Madarik.Application.Features.Blog.Queries.GetBlogPosts
{
    public sealed record GetBlogPostsQuery(string? SearchQuery = null, int Page = 1) : IQuery<PagedResultDto<BlogPostSummaryDto>>;

    public sealed class GetBlogPostsQueryHandler(IBlogReadRepository blogReadRepository)
        : IQueryHandler<GetBlogPostsQuery, PagedResultDto<BlogPostSummaryDto>>
    {
        /// <summary>The lead article plus a ruled list of the rest.</summary>
        public const int PageSize = 13;

        public async ValueTask<PagedResultDto<BlogPostSummaryDto>> Handle(GetBlogPostsQuery request, CancellationToken cancellationToken)
            => await blogReadRepository.GetPostsPageAsync(request.SearchQuery, Math.Max(1, request.Page), PageSize, cancellationToken);
    }

    public sealed class GetBlogPostsQueryValidator : AbstractValidator<GetBlogPostsQuery>
    { public GetBlogPostsQueryValidator() => RuleFor(x => x.SearchQuery!).MaximumLength(Guards.MaxSearch); }
}
