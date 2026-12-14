// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record BlogPostEditDto(
    Guid Id, string TitleEn, string TitleAr, string ExcerptEn, string ExcerptAr,
    string ContentHtmlEn, string ContentHtmlAr, string CoverImageUrl, string AuthorName, Guid CategoryId,
    byte[]? RowVersion = null, string AuthorNameAr = "");

public sealed record GetBlogPostForEditQuery(Guid BlogPostId) : IQuery<BlogPostEditDto?>;

public sealed class GetBlogPostForEditQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetBlogPostForEditQuery, BlogPostEditDto?>
{
    public async ValueTask<BlogPostEditDto?> Handle(GetBlogPostForEditQuery request, CancellationToken ct)
        => await dbContext.BlogPosts
            .AsNoTracking()
            .Where(b => b.Id == request.BlogPostId)
            .Select(b => new BlogPostEditDto(b.Id, b.TitleEn, b.TitleAr, b.ExcerptEn, b.ExcerptAr,
                b.ContentHtmlEn, b.ContentHtmlAr, b.CoverImageUrl, b.AuthorName, b.CategoryId, b.RowVersion, b.AuthorNameAr))
            .FirstOrDefaultAsync(ct);
}

public sealed class GetBlogPostForEditQueryValidator : AbstractValidator<GetBlogPostForEditQuery>
{ public GetBlogPostForEditQueryValidator() => RuleFor(x => x.BlogPostId).Id(); }
