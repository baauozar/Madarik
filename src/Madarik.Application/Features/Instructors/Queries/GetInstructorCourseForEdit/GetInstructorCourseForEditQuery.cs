using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.Queries.GetInstructorCourseForEdit;

public sealed record GetInstructorCourseForEditQuery(Guid CourseId) : IQuery<CourseWithCurriculumDto>;

public sealed class GetInstructorCourseForEditQueryHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser) : IQueryHandler<GetInstructorCourseForEditQuery, CourseWithCurriculumDto>
{
    public async ValueTask<CourseWithCurriculumDto> Handle(GetInstructorCourseForEditQuery request, CancellationToken ct)
    {
        var course = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, ct);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseId);

        if (!currentUser.CanManageCourse(course))
        {
            throw new NotFoundException(nameof(Course), request.CourseId);
        }

        var sections = course.Sections
            .OrderBy(s => s.DisplayOrder)
            .Select(s => new CourseSectionDto(
                s.Id,
                s.TitleEn,
                s.TitleAr,
                s.DisplayOrder,
                s.Lectures
                    .OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)
                    .Select(l => new CourseLectureDto(l.Id, l.TitleEn, l.TitleAr, l.DurationFormatted, l.IsFreePreview, l.DisplayOrder))
                    .ToList()))
            .ToList();

        return new CourseWithCurriculumDto(
            course.Id,
            course.TitleEn,
            course.TitleAr,
            course.Slug,
            course.DescriptionEn,
            course.DescriptionAr,
            course.Price,
            course.ThumbnailUrl,
            course.PromoVideoEmbedUrl,
            course.CategoryId,
            course.TotalDurationMinutes,
            course.IsPopular,
            course.Status,
            course.EnrolledStudentsCount,
            course.Category?.NameEn ?? "General",
            course.Category?.NameAr ?? "عام",
            course.InstructorProfile?.FullNameEn ?? "Instructor",
            course.InstructorProfile?.FullNameAr ?? "مدرّس",
            sections)
        {
            RowVersion = course.EditVersion.ToByteArray(),
            SequentialLectures = course.SequentialLectures,
            CapstoneEnabled = course.CapstoneEnabled,
            CapstoneBriefEn = course.CapstoneBriefEn,
            CapstoneBriefAr = course.CapstoneBriefAr
        };
    }
}

public sealed class GetInstructorCourseForEditQueryValidator : AbstractValidator<GetInstructorCourseForEditQuery>
{ public GetInstructorCourseForEditQueryValidator() => RuleFor(x => x.CourseId).Id(); }
