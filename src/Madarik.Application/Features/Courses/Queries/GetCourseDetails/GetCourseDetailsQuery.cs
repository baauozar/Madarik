using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Domain.Enums;
using Mediator;

namespace Madarik.Application.Features.Courses.Queries.GetCourseDetails
{
    public sealed record GetCourseDetailsQuery(string Slug) : IQuery<CourseDetailsDto?>;

    /// <summary>
    /// An unpublished course (draft / under review / archived) is not shown to the public: 404.
    /// The admin and the course owner see it as a preview. (Anyone who knew the Slug used to be able to open drafts.)
    /// </summary>
    public sealed class GetCourseDetailsQueryHandler(
        ICourseReadRepository courseReadRepository,
        ICurrentUser currentUser)
        : IQueryHandler<GetCourseDetailsQuery, CourseDetailsDto?>
    {
        public async ValueTask<CourseDetailsDto?> Handle(GetCourseDetailsQuery request, CancellationToken cancellationToken)
        {
            var dto = await courseReadRepository.GetBySlugAsync(request.Slug, cancellationToken);
            if (dto is null)
                return null;

            if (dto.Status == CourseStatus.Published)
                return dto;

            var canPreview = currentUser.IsAdmin || CourseOwnership.IsOwner(dto.OwnerUserId, currentUser.UserId);
            return canPreview ? dto : null;
        }
    }

    public sealed class GetCourseDetailsQueryValidator : AbstractValidator<GetCourseDetailsQuery>
    { public GetCourseDetailsQueryValidator() => RuleFor(x => x.Slug).Slug(); }
}
