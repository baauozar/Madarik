using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record AskLectureQuestionCommand(
    Guid CourseLectureId,
    string AuthorUserId,
    string AuthorName,
    int VideoTimestampSeconds,
    string QuestionText) : ICommand<AskQuestionResultDto>;

public sealed class AskLectureQuestionCommandValidator : AbstractValidator<AskLectureQuestionCommand>
{
    public AskLectureQuestionCommandValidator()
    {
        RuleFor(x => x.CourseLectureId).NotEqual(Guid.Empty);
        RuleFor(x => x.AuthorUserId).NotEmpty();
        RuleFor(x => x.QuestionText).NotEmpty().MinimumLength(5).MaximumLength(2000);
    }
}

/// <summary>Returns the new question's id, or <see cref="Guid.Empty"/> when the same question was just saved (a repeated post).</summary>
public sealed class AskLectureQuestionCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IRequestThrottle throttle,
    IRepeatedPostKeyHasher repeatKeys)
    : ICommandHandler<AskLectureQuestionCommand, AskQuestionResultDto>
{
    public async ValueTask<AskQuestionResultDto> Handle(AskLectureQuestionCommand request, CancellationToken ct)
    {
        // 3.1 Enforce enrollment in the course that owns CourseLectureId
        var enrollment = await classroomAccess.EnsureEnrolledByLectureAsync(
            request.AuthorUserId,
            request.CourseLectureId,
            ct);

        var seconds = Math.Clamp(request.VideoTimestampSeconds, 0, 14_400);
        var question = new LectureQuestion(
            request.CourseLectureId,
            request.AuthorUserId,
            request.AuthorName,
            seconds,
            request.QuestionText);

        var key = RepeatedPost.Key(repeatKeys, "question", request.AuthorUserId,
            request.CourseLectureId.ToString("N"), seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), request.QuestionText);
        var saved = await RepeatedPost.SaveOnceAsync(throttle, key, async () =>
        {
            await dbContext.LectureQuestions.AddAsync(question, ct);
            await dbContext.SaveChangesAsync(ct);
        }, ct);

        var instructorUserId = enrollment.Course?.InstructorProfile?.ApplicationUserId;
        return new AskQuestionResultDto(saved ? question.Id : Guid.Empty, instructorUserId);
    }
}

// 3.1 Notice: IsInstructorReply is NOT in the command parameters; it is derived strictly on the server!
public sealed record ReplyLectureQuestionCommand(
    Guid LectureQuestionId,
    string AuthorUserId,
    string AuthorName,
    string AnswerText) : ICommand<Guid>;

public sealed class ReplyLectureQuestionCommandValidator : AbstractValidator<ReplyLectureQuestionCommand>
{
    public ReplyLectureQuestionCommandValidator()
    {
        RuleFor(x => x.LectureQuestionId).NotEqual(Guid.Empty);
        RuleFor(x => x.AuthorUserId).NotEmpty();
        RuleFor(x => x.AnswerText).NotEmpty().MinimumLength(2).MaximumLength(2000);
    }
}

public sealed class ReplyLectureQuestionCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IRealtimeNotificationService notifications)
    : ICommandHandler<ReplyLectureQuestionCommand, Guid>
{
    public async ValueTask<Guid> Handle(ReplyLectureQuestionCommand request, CancellationToken ct)
    {
        // 3.1 Verifies caller is either enrolled in THAT course OR is THAT course's instructor (or Admin)
        var access = await classroomAccess.EnsureParticipantByQuestionAsync(
            request.AuthorUserId,
            request.LectureQuestionId,
            ct);

        var question = await dbContext.LectureQuestions
            .FirstOrDefaultAsync(q => q.Id == request.LectureQuestionId, ct);

        if (question is null || question.IsHidden)
            throw new NotFoundException(nameof(LectureQuestion), request.LectureQuestionId);

        // 3.1 Derived strictly on the server
        bool isInstructorReply = access.IsCourseInstructorOrAdmin;

        var answer = new LectureAnswer(
            request.LectureQuestionId,
            request.AuthorUserId,
            request.AuthorName,
            isInstructorReply,
            request.AnswerText);

        if (isInstructorReply)
        {
            question.MarkResolved();
        }

        await dbContext.LectureAnswers.AddAsync(answer, ct);

        // The author of the question hears about a reply from someone else: stored in their inbox, and live when online.
        var notifyAuthor = !string.Equals(question.AuthorUserId, request.AuthorUserId, StringComparison.Ordinal);
        var noticeEn = isInstructorReply ? "Your instructor answered your lesson question." : "New reply on your lesson question.";
        var noticeAr = isInstructorReply ? "أجاب المدرّس عن سؤالك في الدرس." : "رد جديد على سؤالك في الدرس.";
        if (notifyAuthor)
        {
            var place = await dbContext.CourseLectures.AsNoTracking()
                .Where(l => l.Id == question.CourseLectureId && l.CourseSection != null && l.CourseSection.Course != null)
                .Select(l => new { l.CourseSection!.CourseId, l.CourseSection.Course!.Slug })
                .FirstOrDefaultAsync(ct);
            NoticeInbox.Add(dbContext, question.AuthorUserId, "QuestionAnswered", noticeEn, noticeAr,
                place is null ? null : $"/student/classroom/{place.Slug}/{question.CourseLectureId}", place?.CourseId);
        }

        await dbContext.SaveChangesAsync(ct);

        if (notifyAuthor)
            await notifications.NotifyUserAsync(question.AuthorUserId, "QuestionAnswered", noticeEn, noticeAr, ct);

        return answer.Id;
    }
}

// 3.6 Q&A Report by Enrolled Student
public sealed record ReportLectureQuestionCommand(
    Guid LectureQuestionId,
    string ReporterUserId) : ICommand<bool>;

public sealed class ReportLectureQuestionCommandValidator : AbstractValidator<ReportLectureQuestionCommand>
{
    public ReportLectureQuestionCommandValidator()
    {
        RuleFor(x => x.LectureQuestionId).NotEqual(Guid.Empty);
        RuleFor(x => x.ReporterUserId).NotEmpty();
    }
}

public sealed class ReportLectureQuestionCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess)
    : ICommandHandler<ReportLectureQuestionCommand, bool>
{
    public async ValueTask<bool> Handle(ReportLectureQuestionCommand request, CancellationToken ct)
    {
        await classroomAccess.EnsureEnrolledByQuestionAsync(request.ReporterUserId, request.LectureQuestionId, ct);

        var question = await dbContext.LectureQuestions
            .FirstOrDefaultAsync(q => q.Id == request.LectureQuestionId, ct);

        if (question is null)
            throw new NotFoundException(nameof(LectureQuestion), request.LectureQuestionId);

        question.Report();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// 3.6 Q&A Hide / Restore by Course Instructor or Admin ONLY
public sealed record ModerateLectureQuestionCommand(
    Guid LectureQuestionId,
    string ModeratorUserId,
    bool Hide) : ICommand<bool>;

public sealed class ModerateLectureQuestionCommandValidator : AbstractValidator<ModerateLectureQuestionCommand>
{
    public ModerateLectureQuestionCommandValidator()
    {
        RuleFor(x => x.LectureQuestionId).NotEqual(Guid.Empty);
        RuleFor(x => x.ModeratorUserId).NotEmpty();
    }
}

public sealed class ModerateLectureQuestionCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess)
    : ICommandHandler<ModerateLectureQuestionCommand, bool>
{
    public async ValueTask<bool> Handle(ModerateLectureQuestionCommand request, CancellationToken ct)
    {
        var question = await dbContext.LectureQuestions
            .Include(q => q.CourseLecture)
                .ThenInclude(l => l!.CourseSection)
            .FirstOrDefaultAsync(q => q.Id == request.LectureQuestionId, ct);

        if (question?.CourseLecture?.CourseSection is null)
            throw new NotFoundException(nameof(LectureQuestion), request.LectureQuestionId);

        // Strictly require THAT course's instructor or Admin
        await classroomAccess.EnsureCourseInstructorAsync(
            request.ModeratorUserId,
            question.CourseLecture.CourseSection.CourseId,
            ct);

        if (request.Hide)
            question.Hide();
        else
            question.Restore();

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
