// Admin moderation of course reviews: a searchable, paged list, and a (soft) delete of an abusive or spam review with the statistics recalculated.
using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record AdminReviewItemDto(
    Guid Id,
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    string ReviewerName,
    int Rating,
    string Comment,
    DateTime CreatedAtUtc)
{
    /// <summary>The Arabic course address (/courses/{SlugAr}); empty = the English slug serves both.</summary>
    public string? CourseSlugAr { get; init; }
}

/// <summary>Latest reviews first, with search by name, comment text or course title.</summary>
public sealed record GetAdminReviewsPageQuery(int Page = 1, string? Search = null, int PageSize = 25)
    : IQuery<PagedResultDto<AdminReviewItemDto>>;

public sealed class GetAdminReviewsPageQueryValidator : AbstractValidator<GetAdminReviewsPageQuery>
{
    public GetAdminReviewsPageQueryValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
        RuleFor(x => x.Search!).MaximumLength(Guards.MaxSearch);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class GetAdminReviewsPageQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminReviewsPageQuery, PagedResultDto<AdminReviewItemDto>>
{
    public async ValueTask<PagedResultDto<AdminReviewItemDto>> Handle(GetAdminReviewsPageQuery request, CancellationToken ct)
    {
        var query = dbContext.CourseReviews.AsNoTracking().Where(r => r.Course != null);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim();
            query = query.Where(r => r.ReviewerName.Contains(s) || r.Comment.Contains(s)
                                     || r.Course!.TitleEn.Contains(s) || r.Course!.TitleAr.Contains(s));
        }

        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await query.CountPageAsync(requested, size, ct);

        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc).ThenBy(r => r.Id)
            .Page(window)
            .Select(r => new AdminReviewItemDto(
                r.Id, r.Course!.Slug, r.Course!.TitleEn, r.Course!.TitleAr,
                r.ReviewerName, r.Rating, r.Comment, r.CreatedAtUtc)
            { CourseSlugAr = r.Course!.SlugAr })
            .ToListAsync(ct);

        return new PagedResultDto<AdminReviewItemDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}

/// <summary>Soft-deletes a review (it stays in the log and disappears from the course page). Returns the course Slug, or null if not found.</summary>
public sealed record DeleteCourseReviewCommand(Guid ReviewId) : ICommand<string?>, IInvalidatesPublicCache;

public sealed class DeleteCourseReviewCommandValidator : AbstractValidator<DeleteCourseReviewCommand>
{
    public DeleteCourseReviewCommandValidator() => RuleFor(x => x.ReviewId).Id();
}

public sealed class DeleteCourseReviewCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<DeleteCourseReviewCommand, string?>
{
    public async ValueTask<string?> Handle(DeleteCourseReviewCommand request, CancellationToken ct)
    {
        // The removal and the recounted totals are saved together: a failure between them used to leave the course and
        // the instructor counting a review that was gone.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);

            var review = await dbContext.CourseReviews
                .Include(r => r.Course)
                .FirstOrDefaultAsync(r => r.Id == request.ReviewId, ct);
            if (review is null)
                return null;

            review.MarkDeleted();
            await dbContext.SaveChangesAsync(ct);
            await CourseReviewStats.RecalculateAsync(dbContext, review.CourseId, ct);

            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return review.Course?.Slug ?? string.Empty;
        });
    }
}
