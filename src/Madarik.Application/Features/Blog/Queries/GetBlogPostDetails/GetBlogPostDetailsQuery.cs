using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Blog.DTOs;
using Mediator;

namespace Madarik.Application.Features.Blog.Queries.GetBlogPostDetails
{
    public sealed record GetBlogPostDetailsQuery(string Slug) : IQuery<BlogPostDetailsDto?>;

    public sealed class GetBlogPostDetailsQueryHandler(IBlogReadRepository blogReadRepository)
        : IQueryHandler<GetBlogPostDetailsQuery, BlogPostDetailsDto?>
    {
        public async ValueTask<BlogPostDetailsDto?> Handle(GetBlogPostDetailsQuery request, CancellationToken cancellationToken)
            => await blogReadRepository.GetPostBySlugAsync(request.Slug, cancellationToken);
    }

    public sealed class GetBlogPostDetailsQueryValidator : AbstractValidator<GetBlogPostDetailsQuery>
    { public GetBlogPostDetailsQueryValidator() => RuleFor(x => x.Slug).Slug(); }
}
