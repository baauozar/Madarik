using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Instructors.DTOs;
using Mediator;

namespace Madarik.Application.Features.Instructors.Queries.GetAllInstructors
{
    public sealed record GetAllInstructorsQuery : IQuery<IReadOnlyList<InstructorCardDto>>;

    public sealed class GetAllInstructorsQueryHandler(IInstructorReadRepository instructorReadRepository)
        : IQueryHandler<GetAllInstructorsQuery, IReadOnlyList<InstructorCardDto>>
    {
        public async ValueTask<IReadOnlyList<InstructorCardDto>> Handle(GetAllInstructorsQuery request, CancellationToken cancellationToken)
            => await instructorReadRepository.GetAllInstructorsAsync(cancellationToken);
    }
}
