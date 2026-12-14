using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record AdminAuditLogItemDto(
    Guid Id,
    string ActorUserId,
    string ActorEmail,
    string? ActorNameEn,
    string? ActorNameAr,
    string IpAddress,
    string ActionName,
    string EntityName,
    string EntityId,
    string DetailsSummary,
    DateTime OccurredAtUtc);

public sealed record GetAdminAuditLogsQuery(int Take = 50) : IQuery<IReadOnlyList<AdminAuditLogItemDto>>;

public sealed class GetAdminAuditLogsQueryHandler(IAppDbContext dbContext, IUserDirectory users)
    : IQueryHandler<GetAdminAuditLogsQuery, IReadOnlyList<AdminAuditLogItemDto>>
{
    public const int DetailsSummaryLength = 160;
    private const string SignedInPrefix = "Signed in (";

    public async ValueTask<IReadOnlyList<AdminAuditLogItemDto>> Handle(GetAdminAuditLogsQuery request, CancellationToken ct)
    {
        var take = Math.Clamp(request.Take, 1, 500);

        var rows = await dbContext.AdminAuditLogs
            .AsNoTracking()
            .OrderByDescending(l => l.OccurredAtUtc)
            .Take(take)
            .Select(l => new
            {
                l.Id,
                l.AdminUserId,
                l.AdminEmail,
                l.IpAddress,
                l.ActionName,
                l.TargetEntity,
                l.TargetId,
                l.Details,
                l.OccurredAtUtc
            })
            .ToListAsync(ct);

        var names = (await users.GetDisplayNamesAsync(rows.Select(r => r.AdminUserId).Distinct().ToList(), ct))
            .ToDictionary(n => n.UserId);

        return rows
            .Select(l =>
            {
                var name = names.GetValueOrDefault(l.AdminUserId);
                return new AdminAuditLogItemDto(
                    l.Id,
                    l.AdminUserId,
                    l.AdminEmail,
                    name?.FullNameEn,
                    name?.FullNameAr,
                    l.IpAddress,
                    l.ActionName,
                    l.TargetEntity,
                    l.TargetId,
                    Summarise(l.Details),
                    l.OccurredAtUtc);
            })
            .ToList();
    }

    /// <summary>
    /// Long details are cut for the table, except a sign-in row: the page reads it as «Chrome · Windows» and a cut
    /// inside "Signed in (roles)" broke that, so it stays whole (the sign-in writer already caps the user agent at 120).
    /// </summary>
    public static string Summarise(string details) =>
        details.Length <= DetailsSummaryLength || details.StartsWith(SignedInPrefix, StringComparison.Ordinal)
            ? details
            : details[..DetailsSummaryLength] + "…";
}

public sealed class GetAdminAuditLogsQueryValidator : AbstractValidator<GetAdminAuditLogsQuery>
{ public GetAdminAuditLogsQueryValidator() => RuleFor(x => x.Take).InclusiveBetween(1, 500); }
