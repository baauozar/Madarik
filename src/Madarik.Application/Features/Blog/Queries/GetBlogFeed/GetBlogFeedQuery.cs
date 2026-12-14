using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Blog.DTOs;
using Mediator;

namespace Madarik.Application.Features.Blog.Queries.GetBlogFeed;

/// <summary>The newest articles for the journal's Atom feed (/blog/feed), newest first.</summary>
public sealed record GetBlogFeedQuery(int Count = GetBlogFeedQuery.DefaultCount) : IQuery<IReadOnlyList<BlogPostSummaryDto>>
{
    public const int DefaultCount = 20;
}

public sealed class GetBlogFeedQueryValidator : AbstractValidator<GetBlogFeedQuery>
{
    public GetBlogFeedQueryValidator() => RuleFor(x => x.Count).InclusiveBetween(1, 50);
}

public sealed class GetBlogFeedQueryHandler(IBlogReadRepository blogReadRepository)
    : IQueryHandler<GetBlogFeedQuery, IReadOnlyList<BlogPostSummaryDto>>
{
    public async ValueTask<IReadOnlyList<BlogPostSummaryDto>> Handle(GetBlogFeedQuery request, CancellationToken ct)
        => await blogReadRepository.GetLatestPostsAsync(request.Count, ct);
}
