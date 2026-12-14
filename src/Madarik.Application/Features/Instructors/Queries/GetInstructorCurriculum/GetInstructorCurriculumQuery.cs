// The "Build curriculum" page: the instructor's courses + the active course with lesson attachments and section quiz questions.
// This query used to be written inside CurriculumController.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.Queries.GetInstructorCurriculum;

public sealed record InstructorCurriculumDto(
    IReadOnlyList<CourseWithCurriculumDto> MyCourses,
    CourseWithCurriculumDto? ActiveCourse,
    bool HasProfile);

public sealed record GetInstructorCurriculumQuery(string InstructorUserId, Guid? CourseId) : IQuery<InstructorCurriculumDto>;

public sealed class GetInstructorCurriculumQueryHandler(
    IAppDbContext dbContext,
    IDashboardReadRepository dashboardReadRepository)
    : IQueryHandler<GetInstructorCurriculumQuery, InstructorCurriculumDto>
{
    public async ValueTask<InstructorCurriculumDto> Handle(GetInstructorCurriculumQuery request, CancellationToken ct)
    {
        var dashboard = await dashboardReadRepository.GetInstructorDashboardAsync(request.InstructorUserId, ct);

        var picked = request.CourseId.HasValue
            ? dashboard.MyCourses.FirstOrDefault(c => c.Id == request.CourseId.Value)
            : dashboard.MyCourses.FirstOrDefault();

        // The list carries counts only; the curriculum is loaded for the one course on the page.
        var active = picked is null
            ? null
            : await dashboardReadRepository.GetInstructorCourseCurriculumAsync(request.InstructorUserId, picked.Id, ct);
        if (active is not null)
            active = await EnrichAsync(active, ct);

        return new InstructorCurriculumDto(dashboard.MyCourses, active, dashboard.HasProfile);
    }

    private async Task<CourseWithCurriculumDto> EnrichAsync(CourseWithCurriculumDto course, CancellationToken ct)
    {
        var sectionIds = course.Sections.Select(s => s.Id).ToList();
        var lectureIds = course.Sections.SelectMany(s => s.Lectures.Select(l => l.Id)).ToList();

        var attachments = await dbContext.LectureAttachments
            .AsNoTracking()
            .Where(a => lectureIds.Contains(a.CourseLectureId))
            .Select(a => new { a.CourseLectureId, Dto = new CourseAttachmentItemDto(a.Id, a.TitleEn, a.TitleAr, a.FileUrl) })
            .ToListAsync(ct);

        var questions = await dbContext.QuizQuestions
            .AsNoTracking()
            .Where(q => q.CourseQuiz != null && sectionIds.Contains(q.CourseQuiz.CourseSectionId))
            .OrderBy(q => q.DisplayOrder).ThenBy(q => q.Id)
            .Select(q => new
            {
                q.CourseQuiz!.CourseSectionId,
                Dto = new CourseQuizQuestionItemDto(q.Id, q.QuestionTextEn, q.QuestionTextAr, q.CorrectOptionIndex)
                {
                    OptionA = q.OptionA,
                    OptionB = q.OptionB,
                    OptionC = q.OptionC,
                    OptionD = q.OptionD,
                    RowVersion = q.RowVersion
                }
            })
            .ToListAsync(ct);

        var quizzes = await dbContext.CourseQuizzes
            .AsNoTracking()
            .Where(q => sectionIds.Contains(q.CourseSectionId))
            .Select(q => new
            {
                q.CourseSectionId,
                Dto = new CourseQuizSettingsDto(q.Id, q.TitleEn, q.TitleAr, q.PassingScorePercentage, q.CooldownSeconds) { RowVersion = q.RowVersion }
            })
            .ToListAsync(ct);

        var sections = course.Sections.Select(sec => sec with
        {
            Lectures = sec.Lectures
                .Select(lec => lec with
                {
                    Attachments = attachments.Where(a => a.CourseLectureId == lec.Id).Select(a => a.Dto).ToList()
                })
                .ToList(),
            QuizQuestions = questions.Where(q => q.CourseSectionId == sec.Id).Select(q => q.Dto).ToList(),
            Quiz = quizzes.FirstOrDefault(q => q.CourseSectionId == sec.Id)?.Dto
        }).ToList();

        return course with { Sections = sections };
    }
}

public sealed class GetInstructorCurriculumQueryValidator : AbstractValidator<GetInstructorCurriculumQuery>
{ public GetInstructorCurriculumQueryValidator() => RuleFor(x => x.InstructorUserId).UserId(); }
