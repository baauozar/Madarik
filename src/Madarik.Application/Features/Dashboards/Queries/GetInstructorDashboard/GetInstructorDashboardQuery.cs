using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;

namespace Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard
{
    /// <param name="WithAttentionCounts">
    /// Only the dashboard page shows "Needs you"; the other instructor pages use this query for the course list and
    /// skip the two counts.
    /// </param>
    public sealed record GetInstructorDashboardQuery(string ApplicationUserId, bool WithAttentionCounts = false) : IQuery<InstructorDashboardDto>;

    public sealed class GetInstructorDashboardQueryHandler(IDashboardReadRepository dashboardReadRepository)
        : IQueryHandler<GetInstructorDashboardQuery, InstructorDashboardDto>
    {
        public async ValueTask<InstructorDashboardDto> Handle(GetInstructorDashboardQuery request, CancellationToken cancellationToken)
        {
            var dashboard = await dashboardReadRepository.GetInstructorDashboardAsync(request.ApplicationUserId, cancellationToken);
            if (!request.WithAttentionCounts || !dashboard.HasProfile)
                return dashboard;

            var counts = await dashboardReadRepository.GetInstructorAttentionCountsAsync(dashboard.InstructorProfileId, cancellationToken);
            return dashboard with
            {
                PendingSubmissionsCount = counts.PendingSubmissions,
                UnresolvedQuestionsCount = counts.UnresolvedQuestions
            };
        }
    }

    public sealed class GetInstructorDashboardQueryValidator : AbstractValidator<GetInstructorDashboardQuery>
    { public GetInstructorDashboardQueryValidator() => RuleFor(x => x.ApplicationUserId).UserId(); }
}
