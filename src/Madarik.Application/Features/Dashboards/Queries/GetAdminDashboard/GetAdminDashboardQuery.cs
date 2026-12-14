using Madarik.Application.Common.Interfaces;
using Mediator;

namespace Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard
{
    public sealed record GetAdminDashboardQuery : IQuery<AdminDashboardDto>;

    public sealed class GetAdminDashboardQueryHandler(IDashboardReadRepository dashboardReadRepository)
        : IQueryHandler<GetAdminDashboardQuery, AdminDashboardDto>
    {
        public async ValueTask<AdminDashboardDto> Handle(GetAdminDashboardQuery request, CancellationToken cancellationToken)
            => await dashboardReadRepository.GetAdminDashboardAsync(cancellationToken);
    }
}
