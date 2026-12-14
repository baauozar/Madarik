// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record PendingBlogCommentDto(Guid Id, string AuthorName, string AuthorEmail, string Message, DateTime CreatedAtUtc);

public sealed record GetPendingBlogCommentsQuery : IQuery<IReadOnlyList<PendingBlogCommentDto>>;

public sealed class GetPendingBlogCommentsQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetPendingBlogCommentsQuery, IReadOnlyList<PendingBlogCommentDto>>
{
    /// <summary>Comments are written without signing in: a page limit so a flood of comments does not inflate the review page.</summary>
    public const int MaxShown = 200;

    public async ValueTask<IReadOnlyList<PendingBlogCommentDto>> Handle(GetPendingBlogCommentsQuery request, CancellationToken ct)
        => await dbContext.BlogComments
            .AsNoTracking()
            .Where(c => !c.IsApproved)
            .OrderByDescending(c => c.CreatedAtUtc)
            .Take(MaxShown)
            .Select(c => new PendingBlogCommentDto(c.Id, c.AuthorName, c.AuthorEmail, c.Message, c.CreatedAtUtc))
            .ToListAsync(ct);
}
