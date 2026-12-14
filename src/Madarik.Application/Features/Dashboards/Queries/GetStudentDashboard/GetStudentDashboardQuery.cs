using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;

namespace Madarik.Application.Features.Dashboards.Queries.GetStudentDashboard
{
    public sealed record GetStudentDashboardQuery(string StudentUserId) : IQuery<StudentDashboardDto>;

    public sealed class GetStudentDashboardQueryHandler(IDashboardReadRepository dashboardReadRepository)
        : IQueryHandler<GetStudentDashboardQuery, StudentDashboardDto>
    {
        public async ValueTask<StudentDashboardDto> Handle(GetStudentDashboardQuery request, CancellationToken cancellationToken)
            => await dashboardReadRepository.GetStudentDashboardAsync(request.StudentUserId, cancellationToken);
    }

    public sealed class GetStudentDashboardQueryValidator : AbstractValidator<GetStudentDashboardQuery>
    { public GetStudentDashboardQueryValidator() => RuleFor(x => x.StudentUserId).UserId(); }
}
