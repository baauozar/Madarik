using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;
using Mediator;

namespace Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard;

/// <summary>
/// The categories for the admin pages that only need them (Categories, Blog): those pages used to run the whole admin
/// dashboard query (recent courses with their curricula, every instructor with full bios, messages, the trend).
/// </summary>
public sealed record GetAdminCategoriesQuery : IQuery<IReadOnlyList<CategoryHierarchyDto>>;

public sealed class GetAdminCategoriesQueryHandler(IDashboardReadRepository repository)
    : IQueryHandler<GetAdminCategoriesQuery, IReadOnlyList<CategoryHierarchyDto>>
{
    public async ValueTask<IReadOnlyList<CategoryHierarchyDto>> Handle(GetAdminCategoriesQuery request, CancellationToken ct)
        => await repository.GetAdminCategoriesAsync(ct);
}

/// <summary>Every instructor for the new-course picker: names only.</summary>
public sealed record GetInstructorOptionsQuery : IQuery<IReadOnlyList<InstructorCardDto>>;

public sealed class GetInstructorOptionsQueryHandler(IDashboardReadRepository repository)
    : IQueryHandler<GetInstructorOptionsQuery, IReadOnlyList<InstructorCardDto>>
{
    public async ValueTask<IReadOnlyList<InstructorCardDto>> Handle(GetInstructorOptionsQuery request, CancellationToken ct)
        => await repository.GetInstructorOptionsAsync(ct);
}
