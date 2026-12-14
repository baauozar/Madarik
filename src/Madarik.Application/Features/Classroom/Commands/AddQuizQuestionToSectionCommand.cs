using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

/// <summary>
/// Adds a question to the section quiz: creates the quiz automatically at the first question, then adds later questions to the same quiz.
/// (This is what CurriculumController.AddQuizQuestion calls.)
/// </summary>
public sealed record AddQuizQuestionToSectionCommand(
    Guid CourseSectionId,
    string QuizTitleEn,
    string QuizTitleAr,
    string QuestionTextEn,
    string QuestionTextAr,
    string OptionA,
    string OptionB,
    string OptionC,
    string OptionD,
    int CorrectOptionIndex,
    int PassingScorePercentage = 70) : ICommand<Result<Guid>>, IInvalidatesPublicCache;

public sealed class AddQuizQuestionToSectionCommandValidator : AbstractValidator<AddQuizQuestionToSectionCommand>
{
    public AddQuizQuestionToSectionCommandValidator()
    {
        RuleFor(x => x.CourseSectionId).NotEqual(Guid.Empty);
        RuleFor(x => x.QuizTitleEn).MaximumLength(200);
        RuleFor(x => x.QuizTitleAr).MaximumLength(200);
        RuleFor(x => x.QuestionTextEn).NotEmpty().MaximumLength(600);
        RuleFor(x => x.QuestionTextAr).MaximumLength(600);
        RuleFor(x => x.OptionA).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionB).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionC).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionD).NotEmpty().MaximumLength(300);
        RuleFor(x => x.CorrectOptionIndex).InclusiveBetween(0, 3).WithText("Val_CorrectAnswer", "Choose the correct answer.");
    }
}

public sealed class AddQuizQuestionToSectionCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<AddQuizQuestionToSectionCommand, Result<Guid>>
{
    public async ValueTask<Result<Guid>> Handle(AddQuizQuestionToSectionCommand request, CancellationToken ct)
    {
        var section = await dbContext.CourseSections
            .AsNoTracking()
            .Include(s => s.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(s => s.Id == request.CourseSectionId, ct);

        // Ownership: only the admin or the course instructor (the check used to be in the controller alone)
        if (section?.Course is null ||
            (!currentUser.CanManageCourse(section.Course)))
            throw new NotFoundException(nameof(CourseSection), request.CourseSectionId);   // localized 404, like the other curriculum commands

        var quiz = await dbContext.CourseQuizzes
            .FirstOrDefaultAsync(q => q.CourseSectionId == request.CourseSectionId, ct);

        if (quiz is null)
        {
            var titleEn = string.IsNullOrWhiteSpace(request.QuizTitleEn) ? "Section Quiz" : request.QuizTitleEn;
            var titleAr = string.IsNullOrWhiteSpace(request.QuizTitleAr) ? "اختبار القسم" : request.QuizTitleAr;
            quiz = new CourseQuiz(request.CourseSectionId, titleEn, titleAr, request.PassingScorePercentage);
            await dbContext.CourseQuizzes.AddAsync(quiz, ct);
        }

        var nextOrder = await dbContext.QuizQuestions
            .Where(q => q.CourseQuizId == quiz.Id)
            .Select(q => (int?)q.DisplayOrder)
            .MaxAsync(ct) ?? 0;

        var question = new QuizQuestion(
            quiz.Id,
            request.QuestionTextEn,
            request.QuestionTextAr,
            request.OptionA,
            request.OptionB,
            request.OptionC,
            request.OptionD,
            request.CorrectOptionIndex,
            nextOrder + 1);

        await dbContext.QuizQuestions.AddAsync(question, ct);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, section!.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);

        return Result.Success(question.Id);
    }
}
