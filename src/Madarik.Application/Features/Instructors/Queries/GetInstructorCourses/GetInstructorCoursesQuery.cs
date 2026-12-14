using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Mediator;

namespace Madarik.Application.Features.Instructors.Queries.GetInstructorCourses;

/// <summary>The published courses of one instructor, as the cards the catalogue shows (the instructor profile page).</summary>
public sealed record GetInstructorCoursesQuery(Guid InstructorProfileId) : IQuery<IReadOnlyList<CourseCardDto>>;

public sealed class GetInstructorCoursesQueryValidator : AbstractValidator<GetInstructorCoursesQuery>
{
    public GetInstructorCoursesQueryValidator() => RuleFor(x => x.InstructorProfileId).Id();
}

public sealed class GetInstructorCoursesQueryHandler(ICourseReadRepository courses)
    : IQueryHandler<GetInstructorCoursesQuery, IReadOnlyList<CourseCardDto>>
{
    public async ValueTask<IReadOnlyList<CourseCardDto>> Handle(GetInstructorCoursesQuery request, CancellationToken cancellationToken)
        => await courses.GetByInstructorAsync(request.InstructorProfileId, cancellationToken);
}
