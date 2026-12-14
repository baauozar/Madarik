using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The audit preview (/admin/auditandfinance) and the activity log (/admin/activity) name the person who acted from the
/// user directory, keep the email for a deleted or unknown account, and an empty log is an empty list.
/// </summary>
public sealed class AdminLogQueriesNameTheActorTests
{
    private const string SaraId = "user-sara";

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"AdminLogs_{Guid.NewGuid():N}").Options);

    /// <summary>Knows one account (Sara); every other id has no names.</summary>
    private sealed class OneKnownPerson : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<(string?, string?)>(userId == SaraId ? ("Sara Nasser", "سارة ناصر") : (null, null));
    }

    private static async Task<AppDbContext> SeedAsync()
    {
        var db = NewDb();
        db.AdminAuditLogs.AddRange(
            new AdminAuditLog(SaraId, "sara@test.local", "Login.Success", "ApplicationUser", SaraId, "Signed in (Admin) · curl/8.0",
                occurredAtUtc: TestClock.NowUtc.AddMinutes(-1)),
            new AdminAuditLog("user-gone", "gone@test.local", "Course.Updated", "Course", "c-1", "Title: a → b",
                occurredAtUtc: TestClock.NowUtc.AddMinutes(-2)));
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task AuditPreview_FillsTheActorNamesFromTheDirectory_AndLeavesAnUnknownActorNameless()
    {
        await using var db = await SeedAsync();

        var rows = await new GetAdminAuditLogsQueryHandler(db, new OneKnownPerson()).Handle(new GetAdminAuditLogsQuery(5), default);

        Assert.Equal(2, rows.Count);
        var sara = rows[0];
        Assert.Equal((SaraId, "sara@test.local", "Sara Nasser", "سارة ناصر"), (sara.ActorUserId, sara.ActorEmail, sara.ActorNameEn, sara.ActorNameAr));
        var unknown = rows[1];
        Assert.Equal(("user-gone", "gone@test.local"), (unknown.ActorUserId, unknown.ActorEmail));
        Assert.Null(unknown.ActorNameEn);
        Assert.Null(unknown.ActorNameAr);
    }

    [Fact]
    public async Task ActivityLog_FillsTheActorNamesFromTheDirectory_AndLeavesAnUnknownActorNameless()
    {
        await using var db = await SeedAsync();

        var page = await new GetActivityLogQueryHandler(db, TestClock.New(), new OneKnownPerson())
            .Handle(new GetActivityLogQuery(new ActivityLogFilter()), default);

        Assert.Equal(2, page.TotalCount);
        var sara = page.Items[0];
        Assert.Equal((SaraId, "Sara Nasser", "سارة ناصر"), (sara.ActorUserId, sara.ActorNameEn, sara.ActorNameAr));
        var unknown = page.Items[1];
        Assert.Equal("user-gone", unknown.ActorUserId);
        Assert.Null(unknown.ActorNameEn);
        Assert.Null(unknown.ActorNameAr);
    }

    [Fact]
    public async Task EmptyLog_GivesEmptyLists()
    {
        await using var db = NewDb();

        var preview = await new GetAdminAuditLogsQueryHandler(db, new OneKnownPerson()).Handle(new GetAdminAuditLogsQuery(5), default);
        var page = await new GetActivityLogQueryHandler(db, TestClock.New(), new OneKnownPerson())
            .Handle(new GetActivityLogQuery(new ActivityLogFilter()), default);

        Assert.Empty(preview);
        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
    }
}
