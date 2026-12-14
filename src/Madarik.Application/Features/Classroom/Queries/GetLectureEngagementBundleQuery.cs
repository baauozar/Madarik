using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Queries;

public sealed record GetLectureEngagementBundleQuery(
    Guid EnrollmentId,
    Guid CourseLectureId,
    string StudentUserId,
    int QuestionsPage = 1) : IQuery<LectureEngagementBundleDto>;

public sealed class GetLectureEngagementBundleQueryHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess)
    : IQueryHandler<GetLectureEngagementBundleQuery, LectureEngagementBundleDto>
{
    private const int PageSize = 20;

    public async ValueTask<LectureEngagementBundleDto> Handle(GetLectureEngagementBundleQuery request, CancellationToken ct)
    {
        if (request.CourseLectureId == Guid.Empty)
        {
            return new LectureEngagementBundleDto(
                0,
                false,
                Array.Empty<LectureAttachmentDto>(),
                Array.Empty<StudentLectureNoteDto>(),
                Array.Empty<LectureQuestionDto>(),
                1,
                0,
                false);
        }

        var enrollment = await classroomAccess.EnsureEnrolledByEnrollmentAsync(
            request.StudentUserId,
            request.EnrollmentId,
            request.CourseLectureId,
            ct);

        // The shared rule: an admin, or the course's owner while the account still holds the Instructor role. Comparing
        // the profile's owner alone kept showing moderator-hidden questions to an instructor whose role was removed.
        bool canModerate = await classroomAccess.CanModerateCourseAsync(
            request.StudentUserId, currentUser.IsInRole(AppRoles.Admin), enrollment.CourseId, ct);

        // page * PageSize used to overflow the int limit for a huge number; 50 pages (1000 questions) is more than enough for a single lesson.
        int page = Math.Clamp(request.QuestionsPage, 1, 50);
        int itemsToTake = page * PageSize;

        // Resume: from the completion record if there is one, otherwise from the current watch position on the recording (a lesson not yet completed).
        var lastWatched = enrollment.CompletedLectures
            .Where(lc => lc.CourseLectureId == request.CourseLectureId)
            .Select(lc => (int?)lc.LastWatchedSecond)
            .FirstOrDefault()
            ?? (enrollment.LastWatchedLectureId == request.CourseLectureId ? enrollment.LastWatchedSecond : 0);

        var attachments = await dbContext.LectureAttachments
            .AsNoTracking()
            .Where(a => a.CourseLectureId == request.CourseLectureId)
            .OrderBy(a => a.CreatedAtUtc)
            .Select(a => new LectureAttachmentDto(a.Id, a.TitleEn, a.TitleAr, a.FileUrl, a.FileSizeBytes))
            .ToListAsync(ct);

        var notes = await dbContext.StudentLectureNotes
            .AsNoTracking()
            .Where(n => n.CourseLectureId == request.CourseLectureId && n.StudentUserId == request.StudentUserId)
            .OrderBy(n => n.VideoTimestampSeconds)
            .Select(n => new StudentLectureNoteDto(
                n.Id,
                n.VideoTimestampSeconds,
                Madarik.Domain.Common.ClockText.FromSeconds(n.VideoTimestampSeconds),
                n.NoteContent,
                n.CreatedAtUtc))
            .ToListAsync(ct);

        var questionsBaseQuery = dbContext.LectureQuestions
            .AsNoTracking()
            .Where(q => q.CourseLectureId == request.CourseLectureId && (!q.IsHidden || canModerate));

        int totalQuestionsCount = await questionsBaseQuery.CountAsync(ct);

        var questions = await questionsBaseQuery
            .Include(q => q.Answers)
            .OrderByDescending(q => q.CreatedAtUtc)
            .Take(itemsToTake)
            .Select(q => new LectureQuestionDto(
                q.Id,
                q.AuthorName,
                q.VideoTimestampSeconds,
                Madarik.Domain.Common.ClockText.FromSeconds(q.VideoTimestampSeconds),
                q.QuestionText,
                q.IsResolved,
                q.IsReported,
                q.IsHidden,
                q.CreatedAtUtc,
                q.Answers
                    .OrderBy(a => a.CreatedAtUtc)
                    .Select(a => new LectureAnswerDto(a.Id, a.AuthorName, a.IsInstructorReply, a.AnswerText, a.CreatedAtUtc)
                    { IsMine = a.AuthorUserId == request.StudentUserId })
                    .ToList())
            { IsMine = q.AuthorUserId == request.StudentUserId })
            .ToListAsync(ct);

        bool hasMore = totalQuestionsCount > questions.Count;

        var playedSeconds = await dbContext.LectureWatchProgress
            .AsNoTracking()
            .Where(p => p.EnrollmentId == enrollment.Id && p.CourseLectureId == request.CourseLectureId)
            .Select(p => p.PlayedSeconds)
            .FirstOrDefaultAsync(ct);
        var durationText = await dbContext.CourseLectures
            .AsNoTracking()
            .Where(l => l.Id == request.CourseLectureId)
            .Select(l => l.DurationFormatted)
            .FirstOrDefaultAsync(ct);
        int? requiredSeconds = CourseLecture.ParseDurationSeconds(durationText) is int d
            ? (int)Math.Ceiling(d * CompleteLectureCommandHandler.WatchShareRequired)
            : null;

        return new LectureEngagementBundleDto(
            lastWatched,
            canModerate,
            attachments,
            notes,
            questions,
            page,
            totalQuestionsCount,
            hasMore,
            playedSeconds,
            requiredSeconds);
    }
}

public sealed class GetLectureEngagementBundleQueryValidator : AbstractValidator<GetLectureEngagementBundleQuery>
{
    public GetLectureEngagementBundleQueryValidator()
    {
        RuleFor(x => x.EnrollmentId).Id();
        RuleFor(x => x.CourseLectureId).Id();
        RuleFor(x => x.StudentUserId).UserId();
        RuleFor(x => x.QuestionsPage).InclusiveBetween(1, Guards.MaxPage);
    }
}
