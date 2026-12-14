using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors;

// ═══════════ The instructor's student question inbox ═══════════

public sealed record InstructorQuestionInboxItemDto(
    Guid QuestionId,
    Guid CourseId,
    Guid CourseLectureId,
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    string LectureTitleEn,
    string LectureTitleAr,
    string AuthorName,
    int VideoTimestampSeconds,
    string FormattedTimestamp,
    string QuestionText,
    bool IsResolved,
    bool IsReported,
    bool IsHidden,
    DateTime CreatedAtUtc,
    IReadOnlyList<LectureAnswerDto> Answers);

public sealed record InstructorQuestionsInboxDto(
    string ActiveFilter,
    int UnresolvedCount,
    int ReportedCount,
    int TotalCount,
    IReadOnlyList<InstructorQuestionInboxItemDto> Questions);

/// <summary>
/// Lesson questions from the current instructor's courses (or all courses for an admin who owns none).
/// Filter: unresolved (default) | reported | all. The latest 50 questions.
/// </summary>
public sealed record GetInstructorQuestionsInboxQuery(string? Filter) : IQuery<InstructorQuestionsInboxDto>;

public sealed class GetInstructorQuestionsInboxQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetInstructorQuestionsInboxQuery, InstructorQuestionsInboxDto>
{
    public async ValueTask<InstructorQuestionsInboxDto> Handle(GetInstructorQuestionsInboxQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        var instructorCourseIds = await dbContext.Courses
            .AsNoTracking()
            .Where(c => c.InstructorProfile != null && c.InstructorProfile.ApplicationUserId == userId)
            .Select(c => c.Id)
            .ToListAsync(ct);

        // Only the admin sees the questions of all courses; an instructor with no courses sees an empty inbox (they used to see everyone's questions)
        if (instructorCourseIds.Count == 0 && currentUser.IsAdmin)
        {
            instructorCourseIds = await dbContext.Courses
                .AsNoTracking()
                .Select(c => c.Id)
                .ToListAsync(ct);
        }

        var baseQuery = dbContext.LectureQuestions
            .AsNoTracking()
            .Include(q => q.Answers)
            .Include(q => q.CourseLecture)
                .ThenInclude(l => l!.CourseSection)
                    .ThenInclude(s => s!.Course)
            .Where(q => q.CourseLecture != null &&
                        q.CourseLecture.CourseSection != null &&
                        instructorCourseIds.Contains(q.CourseLecture.CourseSection.CourseId));

        var unresolvedCount = await baseQuery.CountAsync(q => !q.IsResolved && !q.IsHidden, ct);
        var reportedCount = await baseQuery.CountAsync(q => q.IsReported, ct);
        var totalCount = await baseQuery.CountAsync(ct);

        var normalizedFilter = (request.Filter ?? "unresolved").Trim().ToLowerInvariant();
        var filteredQuery = normalizedFilter switch
        {
            "reported" => baseQuery.Where(q => q.IsReported),
            "all" => baseQuery,
            _ => baseQuery.Where(q => !q.IsResolved && !q.IsHidden)
        };

        var rawQuestions = await filteredQuery
            .OrderBy(q => q.IsResolved)
            .ThenByDescending(q => q.IsReported)
            .ThenByDescending(q => q.CreatedAtUtc)
            .Take(50)
            .ToListAsync(ct);

        var items = rawQuestions.Select(q =>
        {
            var course = q.CourseLecture?.CourseSection?.Course;
            var lecture = q.CourseLecture;
            var secs = Math.Max(0, q.VideoTimestampSeconds);

            var answers = q.Answers
                .OrderBy(a => a.CreatedAtUtc)
                .Select(a => new LectureAnswerDto(
                    a.Id,
                    a.AuthorName,
                    a.IsInstructorReply,
                    a.AnswerText,
                    a.CreatedAtUtc))
                .ToList();

            return new InstructorQuestionInboxItemDto(
                q.Id,
                course?.Id ?? Guid.Empty,
                q.CourseLectureId,
                course?.Slug ?? string.Empty,
                course?.TitleEn ?? "Course",
                course?.TitleAr ?? "دورة",
                lecture?.TitleEn ?? "Lesson",
                lecture?.TitleAr ?? "درس",
                q.AuthorName,
                secs,
                Madarik.Domain.Common.ClockText.FromSeconds(secs),
                q.QuestionText,
                q.IsResolved,
                q.IsReported,
                q.IsHidden,
                q.CreatedAtUtc,
                answers);
        }).ToList();

        return new InstructorQuestionsInboxDto(normalizedFilter, unresolvedCount, reportedCount, totalCount, items);
    }
}

// ═══════════ Latest enrollments in the instructor's courses ═══════════

public sealed record GetInstructorRecentEnrollmentsQuery : IQuery<IReadOnlyList<StudentEnrollmentItemDto>>;

public sealed class GetInstructorRecentEnrollmentsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetInstructorRecentEnrollmentsQuery, IReadOnlyList<StudentEnrollmentItemDto>>
{
    public async ValueTask<IReadOnlyList<StudentEnrollmentItemDto>> Handle(GetInstructorRecentEnrollmentsQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        return await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.Course != null &&
                        e.Course.InstructorProfile != null &&
                        e.Course.InstructorProfile.ApplicationUserId == userId)
            .OrderByDescending(e => e.EnrolledAtUtc)
            .Take(50)
            .Select(e => new StudentEnrollmentItemDto(
                e.Id,
                e.CourseId,
                e.StudentDisplayNameEn,
                e.StudentDisplayNameAr,
                e.Course!.TitleEn,
                e.Course!.TitleAr,
                e.Course!.Slug,
                e.Course!.ThumbnailUrl,
                e.Course!.InstructorProfile!.FullNameEn,
                e.Course!.InstructorProfile!.FullNameAr,
                e.ProgressPercentage,
                e.IsCompleted,
                e.EnrolledAtUtc))
            .ToListAsync(ct);
    }
}

public sealed class GetInstructorQuestionsInboxQueryValidator : AbstractValidator<GetInstructorQuestionsInboxQuery>
{
    public GetInstructorQuestionsInboxQueryValidator()
        => RuleFor(x => x.Filter).Must(f => f is null or "" or "unresolved" or "reported" or "all")
            .WithText("Val_QuestionsFilter", "Filter must be unresolved, reported or all.");
}
