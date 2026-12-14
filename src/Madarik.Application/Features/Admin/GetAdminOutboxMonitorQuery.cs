using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record OutboxAdminItemDto(
    Guid Id,
    string Type,
    DateTime OccurredOnUtc,
    DateTime? ProcessedOnUtc,
    int RetryCount,
    bool IsDeadLetter,
    string? Error);

public sealed record GetAdminOutboxMonitorQuery(int Take = 40) : IQuery<IReadOnlyList<OutboxAdminItemDto>>;

public sealed class GetAdminOutboxMonitorQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminOutboxMonitorQuery, IReadOnlyList<OutboxAdminItemDto>>
{
    public async ValueTask<IReadOnlyList<OutboxAdminItemDto>> Handle(GetAdminOutboxMonitorQuery request, CancellationToken ct)
    {
        return await dbContext.OutboxMessages
            .AsNoTracking()
            .OrderByDescending(m => m.OccurredOnUtc)
            .Take(Math.Clamp(request.Take, 1, 500))
            .Select(m => new OutboxAdminItemDto(
                m.Id,
                m.Type,
                m.OccurredOnUtc,
                m.ProcessedOnUtc,
                m.RetryCount,
                m.IsDeadLetter,
                m.Error))
            .ToListAsync(ct);
    }
}

public sealed class GetAdminOutboxMonitorQueryValidator : AbstractValidator<GetAdminOutboxMonitorQuery>
{ public GetAdminOutboxMonitorQueryValidator() => RuleFor(x => x.Take).InclusiveBetween(1, 500); }
