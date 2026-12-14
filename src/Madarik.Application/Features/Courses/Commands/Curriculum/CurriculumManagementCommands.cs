// Instructor studio commands:
// edit a lesson, edit or delete a quiz question, edit a quiz's settings, delete an attachment, and recalculate progress percentages.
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

namespace Madarik.Application.Features.Courses.Commands.Curriculum;

// ═══════════════════════ Edit a lesson ═══════════════════════

public sealed record UpdateCourseLectureCommand(
    Guid CourseId,
    Guid LectureId,
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    string? VideoEmbedUrl,
    bool IsFreePreview,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateCourseLectureCommandValidator : AbstractValidator<UpdateCourseLectureCommand>
{
    public UpdateCourseLectureCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.LectureId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(180);
        RuleFor(x => x.DurationFormatted).NotEmpty().Matches(@"^\d{1,3}:[0-5]\d$")
            .WithText("Val_Duration", "Duration must be in MM:SS format.");
        RuleFor(x => x.VideoEmbedUrl)
            .Must(VideoEmbedAllowlist.IsAllowed)
            .When(x => !string.IsNullOrWhiteSpace(x.VideoEmbedUrl))
            .WithText("Val_VideoUrl", "Video URL must be a YouTube or Vimeo link.");
    }
}

public sealed class UpdateCourseLectureCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<UpdateCourseLectureCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateCourseLectureCommand request, CancellationToken ct)
    {
        var lecture = await dbContext.CourseLectures
            .Include(l => l.CourseSection)
                .ThenInclude(s => s!.Course)
                    .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(l => l.Id == request.LectureId && l.CourseSection != null && l.CourseSection.CourseId == request.CourseId, ct);

        if (lecture?.CourseSection?.Course is null || !currentUser.CanManageCourse(lecture.CourseSection.Course))
            throw new NotFoundException(nameof(CourseLecture), request.LectureId);

        dbContext.ExpectRowVersion(lecture, request.RowVersion);
        lecture.UpdateDetails(request.TitleEn, request.TitleAr, request.DurationFormatted, request.IsFreePreview);
        lecture.UpdateVideoUrl(VideoEmbedAllowlist.TryNormalize(request.VideoEmbedUrl, out var embed) ? embed : null);

        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, lecture!.CourseSection!.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        await dbContext.RefreshCourseDurationAsync(lecture.CourseSection.CourseId, ct);
        return true;
    }
}

// ═══════════════════════ Delete a quiz question ═══════════════════════

public sealed record DeleteQuizQuestionCommand(Guid CourseId, Guid QuestionId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteQuizQuestionCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteQuizQuestionCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteQuizQuestionCommand request, CancellationToken ct)
    {
        var question = await dbContext.QuizQuestions
            .Include(q => q.CourseQuiz)
                .ThenInclude(z => z!.CourseSection)
                    .ThenInclude(s => s!.Course)
                        .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(q => q.Id == request.QuestionId, ct);

        var course = question?.CourseQuiz?.CourseSection?.Course;
        if (course is null || course.Id != request.CourseId || !currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(QuizQuestion), request.QuestionId);

        question!.MarkDeleted();
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Edit a quiz question ═══════════════════════

public sealed record UpdateQuizQuestionCommand(
    Guid CourseId,
    Guid QuestionId,
    string QuestionTextEn,
    string QuestionTextAr,
    string OptionA,
    string OptionB,
    string OptionC,
    string OptionD,
    int CorrectOptionIndex,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateQuizQuestionCommandValidator : AbstractValidator<UpdateQuizQuestionCommand>
{
    public UpdateQuizQuestionCommandValidator()
    {
        RuleFor(x => x.CourseId).Id();
        RuleFor(x => x.QuestionId).Id();
        RuleFor(x => x.QuestionTextEn).NotEmpty().MaximumLength(600);
        RuleFor(x => x.QuestionTextAr).MaximumLength(600);
        RuleFor(x => x.OptionA).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionB).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionC).NotEmpty().MaximumLength(300);
        RuleFor(x => x.OptionD).NotEmpty().MaximumLength(300);
        RuleFor(x => x.CorrectOptionIndex).InclusiveBetween(0, 3).WithText("Val_CorrectAnswer", "Choose the correct answer.");
    }
}

public sealed class UpdateQuizQuestionCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<UpdateQuizQuestionCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateQuizQuestionCommand request, CancellationToken ct)
    {
        var question = await dbContext.QuizQuestions
            .Include(q => q.CourseQuiz)
                .ThenInclude(z => z!.CourseSection)
                    .ThenInclude(s => s!.Course)
                        .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(q => q.Id == request.QuestionId, ct);

        var course = question?.CourseQuiz?.CourseSection?.Course;
        if (course is null || course.Id != request.CourseId || !currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(QuizQuestion), request.QuestionId);

        dbContext.ExpectRowVersion(question!, request.RowVersion);
        question!.Update(request.QuestionTextEn, request.QuestionTextAr,
            request.OptionA, request.OptionB, request.OptionC, request.OptionD, request.CorrectOptionIndex);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Edit the settings of a section quiz ═══════════════════════

public sealed record UpdateQuizSettingsCommand(
    Guid CourseId,
    Guid CourseSectionId,
    string QuizTitleEn,
    string QuizTitleAr,
    int PassingScorePercentage,
    int? CooldownSeconds,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateQuizSettingsCommandValidator : AbstractValidator<UpdateQuizSettingsCommand>
{
    public UpdateQuizSettingsCommandValidator()
    {
        RuleFor(x => x.CourseId).Id();
        RuleFor(x => x.CourseSectionId).Id();
        RuleFor(x => x.QuizTitleEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.QuizTitleAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.PassingScorePercentage).InclusiveBetween(1, 100).WithText("Val_PassMark", "The pass mark must be between 1 and 100.");
        RuleFor(x => x.CooldownSeconds!.Value).InclusiveBetween(0, CourseQuiz.MaxCooldownSeconds)
            .When(x => x.CooldownSeconds is not null)
            .WithText("Val_QuizCooldown", "The wait between attempts must be between 0 and 86400 seconds.");
    }
}

public sealed class UpdateQuizSettingsCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<UpdateQuizSettingsCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateQuizSettingsCommand request, CancellationToken ct)
    {
        var quiz = await dbContext.CourseQuizzes
            .Include(z => z.CourseSection)
                .ThenInclude(s => s!.Course)
                    .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(z => z.CourseSectionId == request.CourseSectionId, ct);

        var course = quiz?.CourseSection?.Course;
        if (course is null || course.Id != request.CourseId || !currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(CourseQuiz), request.CourseSectionId);

        dbContext.ExpectRowVersion(quiz!, request.RowVersion);
        quiz!.UpdateSettings(request.QuizTitleEn, request.QuizTitleAr, request.PassingScorePercentage, request.CooldownSeconds);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Delete a lesson attachment ═══════════════════════

public sealed record DeleteLectureAttachmentCommand(Guid CourseId, Guid AttachmentId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteLectureAttachmentCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteLectureAttachmentCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteLectureAttachmentCommand request, CancellationToken ct)
    {
        var attachment = await dbContext.LectureAttachments
            .Include(a => a.CourseLecture)
                .ThenInclude(l => l!.CourseSection)
                    .ThenInclude(s => s!.Course)
                        .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(a => a.Id == request.AttachmentId, ct);

        var course = attachment?.CourseLecture?.CourseSection?.Course;
        if (course is null || course.Id != request.CourseId || !currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(LectureAttachment), request.AttachmentId);

        attachment!.MarkDeleted();
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class DeleteLectureAttachmentCommandValidator : AbstractValidator<DeleteLectureAttachmentCommand>
{
    public DeleteLectureAttachmentCommandValidator()
    {
        RuleFor(x => x.CourseId).Id();
        RuleFor(x => x.AttachmentId).Id();
    }
}

public sealed class DeleteQuizQuestionCommandValidator : AbstractValidator<DeleteQuizQuestionCommand>
{
    public DeleteQuizQuestionCommandValidator()
    {
        RuleFor(x => x.CourseId).Id();
        RuleFor(x => x.QuestionId).Id();
    }
}
