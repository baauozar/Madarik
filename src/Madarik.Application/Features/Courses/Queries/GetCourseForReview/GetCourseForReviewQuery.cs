using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.Commands.ChangeStatus;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Queries.GetCourseForReview;

// The admin's review page (/admin/courses/{id}/review): the whole course as a student would meet it, whatever its status
// (a deleted course stays hidden by the soft-delete filter), with the normalised video links.
// Admin only: anyone else gets "not found", like a course that does not exist.

public sealed record ReviewAttachmentDto(Guid Id, string TitleEn, string TitleAr, string FileUrl, long FileSizeBytes);

/// <param name="VideoEmbedUrl">The normalised embed link only (never a raw stored link); null when the lesson has no video.</param>
/// <param name="ChangedSinceLastReview">Created or edited after the last admin decision; false when there was none.</param>
public sealed record ReviewLessonDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    bool IsFreePreview,
    string? VideoEmbedUrl,
    DateTime ChangedAtUtc,
    bool ChangedSinceLastReview,
    IReadOnlyList<ReviewAttachmentDto> Attachments);

public sealed record ReviewQuestionDto(string QuestionTextEn, string QuestionTextAr);

public sealed record ReviewQuizDto(
    string TitleEn,
    string TitleAr,
    int PassingScorePercentage,
    int QuestionCount,
    bool ChangedSinceLastReview,
    IReadOnlyList<ReviewQuestionDto> Questions);

public sealed record ReviewSectionDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    DateTime ChangedAtUtc,
    bool ChangedSinceLastReview,
    IReadOnlyList<ReviewLessonDto> Lessons,
    ReviewQuizDto? Quiz);

/// <param name="RowVersion">The course's form token (its EditVersion): Publish/Reject/Archive post it back as RowVersion.</param>
/// <param name="InstructorProfileId">The public profile is /instructors/{InstructorProfileId}.</param>
/// <param name="SubmittedAtUtc">When the course last entered review (from the activity log, else its last change); null unless it is in review.</param>
/// <param name="LastReviewedAtUtc">The last admin publish/reject/archive decision (from the activity log; null when none is kept).</param>
/// <param name="LastRejectionReason">The reason of the last rejection: on the course until it is submitted again, then from the activity log.</param>
public sealed record CourseForReviewDto(
    Guid Id,
    string Slug,
    CourseStatus Status,
    byte[] RowVersion,
    string TitleEn,
    string TitleAr,
    string DescriptionEn,
    string DescriptionAr,
    decimal Price,
    string ThumbnailUrl,
    string? PromoVideoEmbedUrl,
    string CategoryNameEn,
    string CategoryNameAr,
    Guid InstructorProfileId,
    string InstructorNameEn,
    string InstructorNameAr,
    DateTime? SubmittedAtUtc,
    DateTime? LastReviewedAtUtc,
    string? LastRejectionReason,
    bool SequentialLectures,
    bool CapstoneEnabled,
    string? CapstoneBriefEn,
    string? CapstoneBriefAr,
    int LessonCount,
    IReadOnlyList<ReviewSectionDto> Sections)
{
    /// <summary>Passes the publish gate (<c>Course.HasCurriculum</c>: a section with a lesson); false disables Publish with the reason.</summary>
    public bool CanPublish { get; init; }
}

public sealed record GetCourseForReviewQuery(Guid CourseId) : IQuery<CourseForReviewDto>;

public sealed class GetCourseForReviewQueryValidator : AbstractValidator<GetCourseForReviewQuery>
{
    public GetCourseForReviewQueryValidator() => RuleFor(x => x.CourseId).Id();
}

public sealed class GetCourseForReviewQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetCourseForReviewQuery, CourseForReviewDto>
{
    /// <summary>The interceptor's change summary when a course enters review ("Status: Draft → PendingReview").</summary>
    internal const string EnteredReviewMarker = "→ " + nameof(CourseStatus.PendingReview);

    public async ValueTask<CourseForReviewDto> Handle(GetCourseForReviewQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAdmin) throw new NotFoundException(nameof(Course), request.CourseId);

        var course = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections).ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);

        var sectionIds = course.Sections.Select(s => s.Id).ToList();
        var lectureIds = course.Sections.SelectMany(s => s.Lectures.Select(l => l.Id)).ToList();

        var attachments = await dbContext.LectureAttachments.AsNoTracking()
            .Where(a => lectureIds.Contains(a.CourseLectureId))
            .OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id)
            .Select(a => new { a.CourseLectureId, Dto = new ReviewAttachmentDto(a.Id, a.TitleEn, a.TitleAr, a.FileUrl, a.FileSizeBytes) })
            .ToListAsync(ct);

        var quizzes = await dbContext.CourseQuizzes.AsNoTracking()
            .Where(q => sectionIds.Contains(q.CourseSectionId))
            .Select(q => new { q.Id, q.CourseSectionId, q.TitleEn, q.TitleAr, q.PassingScorePercentage, Changed = q.LastModifiedAtUtc ?? q.CreatedAtUtc })
            .ToListAsync(ct);
        var quizIds = quizzes.Select(q => q.Id).ToList();
        var questions = await dbContext.QuizQuestions.AsNoTracking()
            .Where(q => quizIds.Contains(q.CourseQuizId))
            .OrderBy(q => q.DisplayOrder).ThenBy(q => q.Id)
            .Select(q => new { q.CourseQuizId, Changed = q.LastModifiedAtUtc ?? q.CreatedAtUtc, Dto = new ReviewQuestionDto(q.QuestionTextEn, q.QuestionTextAr) })
            .ToListAsync(ct);

        // Both dates come from the activity log; once it is archived (after 180 days) they fall back or stay empty.
        var targetId = course.Id.ToString();
        var courseLog = dbContext.AdminAuditLogs.AsNoTracking()
            .Where(l => l.TargetEntity == nameof(Course) && l.TargetId == targetId);
        var decisions = courseLog.Where(l => l.ActionName.StartsWith(ChangeCourseStatusCommandHandler.DecisionActionPrefix));
        DateTime? lastReviewedAt = await decisions.MaxAsync(l => (DateTime?)l.OccurredAtUtc, ct);

        // Submitting clears the notes on the course, so a re-submitted course shows the reason of its last rejection from the log.
        var rejectionReason = course.AdminReviewNotes;
        if (rejectionReason is null)
        {
            var rejectionAction = ChangeCourseStatusCommandHandler.DecisionActionPrefix + nameof(CourseStatus.Draft);
            var details = await decisions
                .Where(l => l.ActionName == rejectionAction)
                .OrderByDescending(l => l.OccurredAtUtc).ThenByDescending(l => l.Id)
                .Select(l => l.Details)
                .FirstOrDefaultAsync(ct);
            var at = details?.IndexOf(ChangeCourseStatusCommandHandler.NotesSeparator, StringComparison.Ordinal) ?? -1;
            if (at >= 0)
                rejectionReason = details![(at + ChangeCourseStatusCommandHandler.NotesSeparator.Length)..].Trim();
        }
        DateTime? submittedAt = null;
        if (course.Status == CourseStatus.PendingReview)
        {
            submittedAt = await courseLog
                .Where(l => l.ActionName == nameof(Course) + ".Updated" && l.Details.Contains(EnteredReviewMarker))
                .MaxAsync(l => (DateTime?)l.OccurredAtUtc, ct)
                ?? course.LastModifiedAtUtc ?? course.CreatedAtUtc;
        }

        bool Changed(DateTime changedAt) => lastReviewedAt is { } reviewed && changedAt > reviewed;

        var sections = course.Sections.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Id)
            .Select(s =>
            {
                var sectionChanged = s.LastModifiedAtUtc ?? s.CreatedAtUtc;
                var lessons = s.Lectures.OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)
                    .Select(l =>
                    {
                        var lessonChanged = l.LastModifiedAtUtc ?? l.CreatedAtUtc;
                        return new ReviewLessonDto(
                            l.Id, l.TitleEn, l.TitleAr, l.DurationFormatted, l.IsFreePreview, l.VideoEmbedUrl,
                            lessonChanged, Changed(lessonChanged),
                            attachments.Where(a => a.CourseLectureId == l.Id).Select(a => a.Dto).ToList());
                    })
                    .ToList();
                var quiz = quizzes.FirstOrDefault(q => q.CourseSectionId == s.Id);
                ReviewQuizDto? quizDto = null;
                if (quiz is not null)
                {
                    var quizQuestions = questions.Where(q => q.CourseQuizId == quiz.Id).ToList();
                    var quizChanged = quizQuestions.Select(q => q.Changed).Append(quiz.Changed).Max();
                    quizDto = new ReviewQuizDto(quiz.TitleEn, quiz.TitleAr, quiz.PassingScorePercentage, quizQuestions.Count,
                        Changed(quizChanged), quizQuestions.Select(q => q.Dto).ToList());
                }
                return new ReviewSectionDto(s.Id, s.TitleEn, s.TitleAr, sectionChanged, Changed(sectionChanged), lessons, quizDto);
            })
            .ToList();

        return new CourseForReviewDto(
            course.Id, course.Slug, course.Status, course.EditVersion.ToByteArray(),
            course.TitleEn, course.TitleAr, course.DescriptionEn, course.DescriptionAr,
            course.Price, course.ThumbnailUrl, string.IsNullOrWhiteSpace(course.PromoVideoEmbedUrl) ? null : course.PromoVideoEmbedUrl,
            course.Category?.NameEn ?? string.Empty, course.Category?.NameAr ?? string.Empty,
            course.InstructorProfileId, course.InstructorProfile?.FullNameEn ?? string.Empty, course.InstructorProfile?.FullNameAr ?? string.Empty,
            submittedAt, lastReviewedAt, string.IsNullOrWhiteSpace(rejectionReason) ? null : rejectionReason,
            course.SequentialLectures, course.CapstoneEnabled, course.CapstoneBriefEn, course.CapstoneBriefAr,
            sections.Sum(s => s.Lessons.Count), sections)
        { CanPublish = course.HasCurriculum() };
    }
}
