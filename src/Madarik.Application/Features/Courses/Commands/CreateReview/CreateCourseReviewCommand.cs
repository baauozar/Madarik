using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.CreateReview;

/// <summary>Creates a review (or replaces the student's previous review). Returns the new review's Id.</summary>
public sealed record CreateCourseReviewCommand(
    Guid CourseId,
    string StudentUserId,
    string StudentName,
    int Rating,
    string Comment) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateCourseReviewCommandValidator : AbstractValidator<CreateCourseReviewCommand>
{
    public CreateCourseReviewCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.StudentName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Rating).InclusiveBetween(1, 5);
        RuleFor(x => x.Comment).NotEmpty().MinimumLength(CourseReview.CommentMinLength).MaximumLength(CourseReview.CommentMaxLength);
    }
}

public sealed class CreateCourseReviewCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<CreateCourseReviewCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCourseReviewCommand request, CancellationToken ct)
    {
        var courseExists = await dbContext.Courses.AnyAsync(c => c.Id == request.CourseId, ct);
        // The course's own instructor never rates it, even with an enrolment from before they owned it.
        if (!courseExists || await dbContext.IsOwnCourseAsync(currentUser, request.StudentUserId, request.CourseId, ct))
            throw new NotFoundException(nameof(Course), request.CourseId);

        // Reviews are available only to those actually enrolled
        var isEnrolled = await dbContext.Enrollments
            .AnyAsync(e => e.CourseId == request.CourseId && e.StudentUserId == request.StudentUserId, ct);

        if (!isEnrolled)
        {
            throw new BusinessRuleException(
                "Only enrolled students can review this course.",
                "التقييم متاح فقط للطلاب الملتحقين بهذه الدورة.");
        }

        Guid reviewId;
        try
        {
            reviewId = await SaveAsync(request, ct);
        }
        catch (DbUpdateException)
        {
            // Two concurrent submissions with no previous review: the unique index rejects the second, so it overwrites what the first saved.
            // Any other failure (no competing row saved) is thrown as it is, instead of being treated as a race.
            dbContext.ResetTracking();
            var competingRowSaved = await dbContext.CourseReviews.AsNoTracking()
                .AnyAsync(r => r.CourseId == request.CourseId && r.ReviewerUserId == request.StudentUserId, ct);
            if (!competingRowSaved)
                throw;
            reviewId = await SaveAsync(request, ct);
        }

        await CourseReviewStats.RecalculateAsync(dbContext, request.CourseId, ct);
        return reviewId;
    }

    private async Task<Guid> SaveAsync(CreateCourseReviewCommand request, CancellationToken ct)
    {
        // One review per student: its own row is rewritten.
        var existing = await dbContext.CourseReviews
            .Where(r => r.CourseId == request.CourseId && r.ReviewerUserId == request.StudentUserId)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var review = existing.FirstOrDefault();
        foreach (var extra in existing.Skip(1))
        {
            extra.MarkDeleted();   // the interceptor stamps when and by whom
        }

        if (review is null)
        {
            review = new CourseReview(
                request.CourseId,
                request.StudentName,
                reviewerAvatarUrl: null,
                request.Comment,
                request.Rating,
                request.StudentUserId);
            await dbContext.CourseReviews.AddAsync(review, ct);
        }
        else
        {
            review.Rewrite(request.StudentName, request.Comment, request.Rating);
        }

        await dbContext.SaveChangesAsync(ct);
        return review.Id;
    }
}
