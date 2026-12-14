using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

/// <summary>
/// A student withdraws their own lesson question, and its replies go with it. Only the author with a live
/// enrolment in the course may do it; anyone else, a refunded student and a second delete get not found. A question is
/// reported through its own flag, which goes with it, so there are no reports to close.
/// </summary>
public sealed record DeleteMyLectureQuestionCommand(Guid LectureQuestionId) : ICommand<bool>;

public sealed class DeleteMyLectureQuestionCommandValidator : AbstractValidator<DeleteMyLectureQuestionCommand>
{
    public DeleteMyLectureQuestionCommandValidator() => RuleFor(x => x.LectureQuestionId).Id();
}

public sealed class DeleteMyLectureQuestionCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IActivityLogger activityLogger)
    : ICommandHandler<DeleteMyLectureQuestionCommand, bool>
{
    public const string Action = "LectureQuestion.DeletedByAuthor";

    public async ValueTask<bool> Handle(DeleteMyLectureQuestionCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new NotFoundException(nameof(LectureQuestion), request.LectureQuestionId);

        // The enrolment filter drops a refunded (soft-deleted) enrolment, so a refunded author is not found too.
        var question = await dbContext.LectureQuestions
            .FirstOrDefaultAsync(q => q.Id == request.LectureQuestionId && q.AuthorUserId == userId
                && q.CourseLecture != null && q.CourseLecture.CourseSection != null
                && dbContext.Enrollments.Any(e => e.StudentUserId == userId && e.CourseId == q.CourseLecture!.CourseSection!.CourseId), ct)
            ?? throw new NotFoundException(nameof(LectureQuestion), request.LectureQuestionId);

        // The database cascade runs only on a hard delete: each live reply is soft-deleted here, in the same save.
        var replies = await dbContext.LectureAnswers.Where(a => a.LectureQuestionId == question.Id).ToListAsync(ct);
        replies.ForEach(a => a.MarkDeleted());
        question.MarkDeleted();

        await activityLogger.StageAsync(Action, nameof(LectureQuestion), question.Id.ToString(), $"Id={question.Id}", ct);
        await OwnItemDelete.SaveOnceAsync(dbContext, nameof(LectureQuestion), question.Id, ct);
        return true;
    }
}

/// <summary>
/// A student withdraws their own reply to a lesson question; the question stays. Only the author with a live
/// enrolment in the course may do it; anyone else, a refunded student and a second delete get not found.
/// </summary>
public sealed record DeleteMyLectureAnswerCommand(Guid LectureAnswerId) : ICommand<bool>;

public sealed class DeleteMyLectureAnswerCommandValidator : AbstractValidator<DeleteMyLectureAnswerCommand>
{
    public DeleteMyLectureAnswerCommandValidator() => RuleFor(x => x.LectureAnswerId).Id();
}

public sealed class DeleteMyLectureAnswerCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IActivityLogger activityLogger)
    : ICommandHandler<DeleteMyLectureAnswerCommand, bool>
{
    public const string Action = "LectureAnswer.DeletedByAuthor";

    public async ValueTask<bool> Handle(DeleteMyLectureAnswerCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new NotFoundException(nameof(LectureAnswer), request.LectureAnswerId);

        // The question must be live as well: a reply under a deleted question went with it.
        var answer = await dbContext.LectureAnswers
            .FirstOrDefaultAsync(a => a.Id == request.LectureAnswerId && a.AuthorUserId == userId
                && a.LectureQuestion != null && a.LectureQuestion.CourseLecture != null && a.LectureQuestion.CourseLecture.CourseSection != null
                && dbContext.Enrollments.Any(e => e.StudentUserId == userId && e.CourseId == a.LectureQuestion!.CourseLecture!.CourseSection!.CourseId), ct)
            ?? throw new NotFoundException(nameof(LectureAnswer), request.LectureAnswerId);

        answer.MarkDeleted();
        await activityLogger.StageAsync(Action, nameof(LectureAnswer), answer.Id.ToString(), $"Id={answer.Id}", ct);
        await OwnItemDelete.SaveOnceAsync(dbContext, nameof(LectureAnswer), answer.Id, ct);
        return true;
    }
}

internal static class OwnItemDelete
{
    /// <summary>A second delete that read the row before the first one saved loses on the row version: the item is already gone.</summary>
    public static async Task SaveOnceAsync(IAppDbContext dbContext, string entity, Guid id, CancellationToken ct)
    {
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new NotFoundException(entity, id);
        }
    }
}
