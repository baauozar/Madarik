using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Classroom.Queries;

public sealed record GetClassroomQuery(
    string StudentUserId,
    string CourseSlug,
    Guid? LectureId = null) : IQuery<ClassroomViewDto>;

public sealed class GetClassroomQueryHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IOptions<ClassroomOptions> classroomOptions,
    TimeProvider clock)
    : IQueryHandler<GetClassroomQuery, ClassroomViewDto>
{
    public async ValueTask<ClassroomViewDto> Handle(GetClassroomQuery request, CancellationToken ct)
    {
        var course = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Slug == request.CourseSlug, ct);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseSlug);

        var enrollment = await classroomAccess.EnsureEnrolledByCourseAsync(request.StudentUserId, course.Id, ct);

        var completedSet = enrollment.CompletedLectures
            .Select(lc => lc.CourseLectureId)
            .ToHashSet();

        var sectionIds = course.Sections.Select(s => s.Id).ToList();
        var quizzes = await dbContext.CourseQuizzes
            .AsNoTracking()
            .Include(q => q.Questions)
            .Where(q => sectionIds.Contains(q.CourseSectionId))
            .ToListAsync(ct);

        var quizIds = quizzes.Select(q => q.Id).ToList();
        var attempts = await dbContext.QuizAttempts
            .AsNoTracking()
            .Where(a => quizIds.Contains(a.CourseQuizId) && a.StudentUserId == request.StudentUserId)
            .ToListAsync(ct);

        int maxAttempts = classroomOptions.Value.MaxQuizAttempts;
        var window = TimeSpan.FromHours(classroomOptions.Value.QuizAttemptWindowHours);
        var windowStart = clock.GetUtcNow().UtcDateTime - window;
        var sectionsDto = new List<ClassroomSectionItemDto>();
        var flatLectures = new List<ClassroomLectureItemDto>();
        var lockedSet = course.LockedLectureIds(completedSet);

        foreach (var sec in course.Sections.OrderBy(s => s.DisplayOrder))
        {
            var lecList = sec.Lectures
                .OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)
                .Select(l => new ClassroomLectureItemDto(
                    l.Id, l.TitleEn, l.TitleAr, l.DurationFormatted, l.DisplayOrder, completedSet.Contains(l.Id),
                    lockedSet.Contains(l.Id)))
                .ToList();

            flatLectures.AddRange(lecList);

            var quiz = quizzes.FirstOrDefault(q => q.CourseSectionId == sec.Id);
            ClassroomQuizDto? quizDto = null;
            if (quiz is not null)
            {
                var userAttempts = attempts.Where(a => a.CourseQuizId == quiz.Id).ToList();
                int? bestScore = userAttempts.Count > 0 ? userAttempts.Max(a => a.ScorePercentage) : null;
                bool passed = userAttempts.Any(a => a.IsPassed);
                var recent = userAttempts.Where(a => a.AttemptedAtUtc > windowStart).Select(a => a.AttemptedAtUtc).ToList();

                quizDto = new ClassroomQuizDto(
                    quiz.Id,
                    sec.Id,
                    quiz.TitleEn,
                    quiz.TitleAr,
                    quiz.PassingScorePercentage,
                    bestScore,
                    passed,
                    recent.Count,
                    maxAttempts,
                    quiz.Questions.Select(qq => new ClassroomQuestionDto(
                        qq.Id, qq.QuestionTextEn, qq.QuestionTextAr, qq.OptionA, qq.OptionB, qq.OptionC, qq.OptionD)).ToList(),
                    recent.Count >= maxAttempts ? recent.Min() + window : null);
            }

            sectionsDto.Add(new ClassroomSectionItemDto(sec.Id, sec.TitleEn, sec.TitleAr, sec.DisplayOrder, lecList, quizDto));
        }

        if (flatLectures.Count == 0)
        {
            return new ClassroomViewDto(
                enrollment.Id,
                course.Id,
                course.Slug,
                course.TitleEn,
                course.TitleAr,
                course.PromoVideoEmbedUrl,
                enrollment.ProgressPercentage,
                enrollment.IsCompleted,
                enrollment.CertificateVerificationCode ?? string.Empty,
                HasNoLectures: true,
                ActiveLecture: null,
                NextLectureId: null,
                sectionsDto,
                LatestProjectSubmission: null)
            {
                SequentialLectures = course.SequentialLectures,
                CapstoneEnabled = course.CapstoneEnabled,
                CapstoneBriefEn = course.CapstoneBriefEn,
                CapstoneBriefAr = course.CapstoneBriefAr
            };
        }

        ClassroomLectureItemDto activeLecture;
        var requestedLocked = false;
        if (request.LectureId.HasValue && request.LectureId.Value != Guid.Empty)
        {
            var requested = flatLectures.FirstOrDefault(l => l.Id == request.LectureId.Value);
            if (requested is null)
                throw new NotFoundException(nameof(CourseLecture), request.LectureId.Value);
            requestedLocked = requested.IsLocked;
            activeLecture = requested.IsLocked
                ? flatLectures.First(l => !l.IsCompleted)
                : requested;
        }
        else
        {
            activeLecture = flatLectures.FirstOrDefault(l => !l.IsCompleted) ?? flatLectures[^1];
        }

        int activeIdx = flatLectures.FindIndex(l => l.Id == activeLecture.Id);
        Guid? nextLectureId = activeIdx >= 0 && activeIdx + 1 < flatLectures.Count
            ? flatLectures[activeIdx + 1].Id
            : null;

        // The video of the active lesson itself (the classroom used to show the course promo video for all lessons!)
        // If the instructor did not set a video for the lesson, we fall back to the promo video.
        var activeEntity = course.Sections.SelectMany(s => s.Lectures).First(l => l.Id == activeLecture.Id);
        var activeVideoUrl =
            VideoEmbedAllowlist.TryNormalize(activeEntity.VideoEmbedUrl ?? activeEntity.VideoUrl, out var lectureEmbed)
                ? lectureEmbed
                : VideoEmbedAllowlist.TryNormalize(course.PromoVideoEmbedUrl, out var promoEmbed)
                    ? promoEmbed
                    : string.Empty;   // never a stored link the allowlist refuses (older rows): the page shows "no video"

        var latestSub = !course.CapstoneEnabled ? null : await dbContext.ProjectSubmissions
            .AsNoTracking()
            .Where(p => p.EnrollmentId == enrollment.Id)
            .OrderByDescending(p => p.SubmittedAtUtc)
            .Select(p => new ProjectSubmissionDto(
                p.Id, p.EnrollmentId, course.TitleEn, course.TitleAr, p.StudentName,
                p.GitHubRepositoryUrl, p.StudentNotes, p.InstructorFeedback, p.Status, p.SubmittedAtUtc))
            .FirstOrDefaultAsync(ct);

        return new ClassroomViewDto(
            enrollment.Id,
            course.Id,
            course.Slug,
            course.TitleEn,
            course.TitleAr,
            activeVideoUrl,
            enrollment.ProgressPercentage,
            enrollment.IsCompleted,
            enrollment.CertificateVerificationCode ?? string.Empty,
            HasNoLectures: false,
            activeLecture,
            nextLectureId,
            sectionsDto,
            latestSub)
        {
            SequentialLectures = course.SequentialLectures,
            CapstoneEnabled = course.CapstoneEnabled,
            CapstoneBriefEn = course.CapstoneBriefEn,
            CapstoneBriefAr = course.CapstoneBriefAr,
            RequestedLectureLocked = requestedLocked
        };
    }
}

public sealed class GetClassroomQueryValidator : AbstractValidator<GetClassroomQuery>
{
    public GetClassroomQueryValidator()
    {
        RuleFor(x => x.StudentUserId).UserId();
        RuleFor(x => x.CourseSlug).Slug();
    }
}
