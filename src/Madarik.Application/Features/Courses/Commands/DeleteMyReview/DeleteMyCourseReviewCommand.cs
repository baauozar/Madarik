using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.DeleteMyReview;

/// <summary>
/// A student withdraws their own review. Only the author with a live enrolment in the course may do it; anyone
/// else, a refunded student and a second delete get not found. The rating counts are recounted in the same transaction.
/// </summary>
public sealed record DeleteMyCourseReviewCommand(Guid ReviewId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteMyCourseReviewCommandValidator : AbstractValidator<DeleteMyCourseReviewCommand>
{
    public DeleteMyCourseReviewCommandValidator() => RuleFor(x => x.ReviewId).Id();
}

public sealed class DeleteMyCourseReviewCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IActivityLogger activityLogger)
    : ICommandHandler<DeleteMyCourseReviewCommand, bool>
{
    public const string Action = "CourseReview.DeletedByAuthor";

    public async ValueTask<bool> Handle(DeleteMyCourseReviewCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new NotFoundException(nameof(CourseReview), request.ReviewId);

        try
        {
            // Same shape as the admin delete: the removal and the recounted totals commit together.
            var strategy = dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                dbContext.ResetTracking();
                await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);

                // The enrolment filter drops a refunded (soft-deleted) enrolment, so a refunded author is not found too.
                var review = await dbContext.CourseReviews
                    .FirstOrDefaultAsync(r => r.Id == request.ReviewId && r.ReviewerUserId == userId
                        && dbContext.Enrollments.Any(e => e.CourseId == r.CourseId && e.StudentUserId == userId), ct)
                    ?? throw new NotFoundException(nameof(CourseReview), request.ReviewId);

                review.MarkDeleted();
                await activityLogger.StageAsync(Action, nameof(CourseReview), review.Id.ToString(), $"Id={review.Id}", ct);
                await dbContext.SaveChangesAsync(ct);
                await CourseReviewStats.RecalculateAsync(dbContext, review.CourseId, ct);

                if (transaction is not null)
                    await transaction.CommitAsync(ct);
                return true;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            // A second delete that read the row before the first one saved: the review is already gone.
            throw new NotFoundException(nameof(CourseReview), request.ReviewId);
        }
    }
}
