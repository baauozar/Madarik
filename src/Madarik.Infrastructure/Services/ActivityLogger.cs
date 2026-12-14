using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Microsoft.AspNetCore.Http;

namespace Madarik.Infrastructure.Services;

public sealed class ActivityLogger(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IHttpContextAccessor httpContextAccessor) : IActivityLogger
{
    private const int MaxDetailsLength = 1990;

    public async Task LogAsync(string action, string targetEntity, string targetId, string details,
        CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
    {
        await StageAsync(action, targetEntity, targetId, details, ct, actorUserId, actorEmail);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task StageAsync(string action, string targetEntity, string targetId, string details,
        CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
    {
        var http = httpContextAccessor.HttpContext;
        var ip = http?.Connection.RemoteIpAddress?.ToString() ?? "system";
        var safeDetails = details ?? string.Empty;
        if (safeDetails.Length > MaxDetailsLength)
            safeDetails = safeDetails[..MaxDetailsLength];

        await dbContext.AdminAuditLogs.AddAsync(new AdminAuditLog(
            actorUserId ?? currentUser.UserId ?? "system",
            actorEmail ?? currentUser.Email ?? "system",
            action,
            targetEntity,
            targetId,
            safeDetails,
            ip), ct);
    }
}
