using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

// The full activity log (who signed in / added / edited / deleted)
public sealed record ActivityLogFilter(
    string? User = null,
    string? Action = null,
    string? Entity = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Page = 1,
    int PageSize = 50);

public sealed record ActivityLogItemDto(
    Guid Id,
    DateTime OccurredAtUtc,
    string ActorEmail,
    string ActorUserId,
    string ActionName,
    string EntityName,
    string EntityId,
    string Details,
    string IpAddress,
    string? ActorNameEn,
    string? ActorNameAr);

public sealed record ActivityLogPageDto(
    IReadOnlyList<ActivityLogItemDto> Items,
    int TotalCount,
    int Page,
    int TotalPages,
    IReadOnlyList<string> KnownActions,
    IReadOnlyList<string> KnownEntities,
    int LoginsToday,
    int FailedLoginsToday,
    int DeletionsToday,
    int ChangesToday);

public sealed record GetActivityLogQuery(ActivityLogFilter Filter) : IQuery<ActivityLogPageDto>;

public sealed class GetActivityLogQueryHandler(IAppDbContext dbContext, TimeProvider clock, IUserDirectory users)
    : IQueryHandler<GetActivityLogQuery, ActivityLogPageDto>
{
    public async ValueTask<ActivityLogPageDto> Handle(GetActivityLogQuery request, CancellationToken ct)
    {
        var f = request.Filter;
        var query = Filtered(dbContext.AdminAuditLogs.AsNoTracking(), f);

        var window = await query.CountPageAsync(f.Page, Math.Clamp(f.PageSize, 10, 500), ct);

        var rows = await query
            .OrderByDescending(l => l.OccurredAtUtc).ThenBy(l => l.Id)
            .Page(window)
            .Select(l => new
            {
                l.Id,
                l.OccurredAtUtc,
                l.AdminEmail,
                l.AdminUserId,
                l.ActionName,
                l.TargetEntity,
                l.TargetId,
                l.Details,
                l.IpAddress
            })
            .ToListAsync(ct);

        // The person, not only the address: the account name next to each row (one query for the page).
        var names = (await users.GetDisplayNamesAsync(rows.Select(r => r.AdminUserId).Distinct().ToList(), ct))
            .ToDictionary(n => n.UserId);
        var items = rows
            .Select(l =>
            {
                var name = names.GetValueOrDefault(l.AdminUserId);
                return new ActivityLogItemDto(
                    l.Id, l.OccurredAtUtc, l.AdminEmail, l.AdminUserId, l.ActionName,
                    l.TargetEntity, l.TargetId, l.Details, l.IpAddress, name?.FullNameEn, name?.FullNameAr);
            })
            .ToList();

        var since = clock.GetUtcNow().UtcDateTime.Date;
        var today = dbContext.AdminAuditLogs.AsNoTracking().Where(l => l.OccurredAtUtc >= since);

        var knownActions = await dbContext.AdminAuditLogs.AsNoTracking()
            .Select(l => l.ActionName).Distinct().OrderBy(x => x).Take(200).ToListAsync(ct);
        var knownEntities = await dbContext.AdminAuditLogs.AsNoTracking()
            .Select(l => l.TargetEntity).Distinct().OrderBy(x => x).Take(100).ToListAsync(ct);

        return new ActivityLogPageDto(
            items,
            window.Total,
            window.Page,
            window.TotalPages,
            knownActions,
            knownEntities,
            LoginsToday: await today.CountAsync(l => l.ActionName == "Login.Success", ct),
            FailedLoginsToday: await today.CountAsync(l => l.ActionName == "Login.Failed" || l.ActionName == "Login.UnknownEmail" || l.ActionName == "AccountLockoutTriggered", ct),
            DeletionsToday: await today.CountAsync(l => l.ActionName.EndsWith(".Deleted"), ct),
            ChangesToday: await today.CountAsync(ct));
    }

    /// <summary>The filter form: who (email or account id), what action, which kind of item, between which dates.</summary>
    private static IQueryable<AdminAuditLog> Filtered(IQueryable<AdminAuditLog> query, ActivityLogFilter f)
    {
        if (!string.IsNullOrWhiteSpace(f.User))
        {
            var u = f.User.Trim();
            query = query.Where(l => l.AdminEmail.Contains(u) || l.AdminUserId == u);
        }

        if (!string.IsNullOrWhiteSpace(f.Action))
        {
            var a = f.Action.Trim();
            query = query.Where(l => l.ActionName.Contains(a));
        }

        if (!string.IsNullOrWhiteSpace(f.Entity))
            query = query.Where(l => l.TargetEntity == f.Entity);

        if (f.FromUtc.HasValue)
            query = query.Where(l => l.OccurredAtUtc >= f.FromUtc.Value);

        if (f.ToUtc.HasValue)
            query = query.Where(l => l.OccurredAtUtc < f.ToUtc.Value.Date.AddDays(1));

        return query;
    }
}

public sealed class GetActivityLogQueryValidator : AbstractValidator<GetActivityLogQuery>
{
    public GetActivityLogQueryValidator()
    {
        RuleFor(x => x.Filter).NotNull();
        RuleFor(x => x.Filter.User!).MaximumLength(Guards.MaxSearch);
        RuleFor(x => x.Filter.Action!).MaximumLength(Guards.MaxSearch);
        RuleFor(x => x.Filter.Entity!).MaximumLength(Guards.MaxSearch);
        RuleFor(x => x.Filter.Page).InclusiveBetween(1, Guards.MaxPage);
        RuleFor(x => x.Filter.PageSize).InclusiveBetween(1, 1000);
        RuleFor(x => x.Filter)
            .Must(f => f.FromUtc is null || f.ToUtc is null || f.FromUtc <= f.ToUtc)
            .WithText("Val_DateRange", "The 'from' date must be before the 'to' date.");
    }
}
