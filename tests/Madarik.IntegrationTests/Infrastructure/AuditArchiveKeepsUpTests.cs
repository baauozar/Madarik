using Madarik.Domain.Entities;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The archive took one batch of 1,000 rows every 12 hours: above about 2,000 audited writes a day the backlog grew and
/// emails and IP addresses stayed in the live table past the 180 days. One run now drains batch after batch. SQLite,
/// because the delete is ExecuteDelete.
/// </summary>
public sealed class AuditArchiveKeepsUpTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"audit-archive-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static readonly DateTime Cutoff = TestClock.NowUtc.AddDays(-180);

    [Fact]
    public async Task OneRun_ArchivesTheWholeBacklog_InSeveralFiles()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            for (var i = 0; i < 2500; i++)
                db.AdminAuditLogs.Add(new AdminAuditLog("admin", "admin@example.com", "Edit", "Course", $"{i}", "{}", occurredAtUtc: Cutoff.AddDays(-1).AddMinutes(-i)));
            db.AdminAuditLogs.Add(new AdminAuditLog("admin", "admin@example.com", "Edit", "Course", "recent", "{}", occurredAtUtc: Cutoff.AddDays(1)));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            var archived = await DatabaseHousekeepingBackgroundService.ArchiveOldAuditLogsAsync(
                db, Cutoff, _folder, new EphemeralDataProtectionProvider().CreateProtector("test"), NullLogger.Instance, default);

            Assert.Equal(2500, archived);
            Assert.Equal(["recent"], await db.AdminAuditLogs.Select(a => a.TargetId).ToListAsync());
        }

        Assert.Equal(3, Directory.GetFiles(_folder, "audit-archive-*.json.protected").Length);
    }

    [Fact]
    public async Task WithoutAnArchiveFolder_NothingIsDeleted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.AdminAuditLogs.Add(new AdminAuditLog("admin", "admin@example.com", "Edit", "Course", "old", "{}", occurredAtUtc: Cutoff.AddDays(-5)));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(0, await DatabaseHousekeepingBackgroundService.ArchiveOldAuditLogsAsync(
                db, Cutoff, null, new EphemeralDataProtectionProvider().CreateProtector("test"), NullLogger.Instance, default));
            Assert.Equal(1, await db.AdminAuditLogs.CountAsync());
        }
    }

    [Fact]
    public async Task ABatchWhoseCommitFails_IsArchivedOnceWhenRetried()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            for (var i = 0; i < 1500; i++)
                db.AdminAuditLogs.Add(new AdminAuditLog("admin", "admin@example.com", "Edit", "Course", $"old-{i}", "{}", occurredAtUtc: Cutoff.AddDays(-5).AddSeconds(i)));
            await db.SaveChangesAsync();
        }

        var protector = new EphemeralDataProtectionProvider().CreateProtector("test");
        await using (var db = database.NewContext())
        {
            // Each batch in its own transaction, like SQL Server; the first commit fails once, and the strategy retries it.
            var failures = 1;
            async Task<int?> Step(Func<Task<int>> work)
            {
                while (true)
                {
                    db.ChangeTracker.Clear();
                    await using var transaction = await db.Database.BeginTransactionAsync();
                    var done = await work();
                    if (failures-- > 0)
                        continue;   // rolled back: the file is on disk, the deletes are not
                    await transaction.CommitAsync();
                    return done;
                }
            }

            Assert.Equal(1500, await DatabaseHousekeepingBackgroundService.ArchiveOldAuditLogsAsync(
                db, Cutoff, _folder, protector, NullLogger.Instance, default, Step));
            Assert.Equal(0, await db.AdminAuditLogs.CountAsync());
        }

        // Two batches, two files: the retried batch rewrote its own file instead of adding a copy of the same rows.
        var files = Directory.GetFiles(_folder, "audit-archive-*.json.protected");
        Assert.Equal(2, files.Length);
        var ids = files.SelectMany(f => System.Text.Json.JsonDocument.Parse(protector.Unprotect(File.ReadAllBytes(f))).RootElement
            .EnumerateArray().Select(e => e.GetProperty("TargetId").GetString())).ToList();
        Assert.Equal(1500, ids.Count);
        Assert.Equal(1500, ids.Distinct().Count());
    }
}
