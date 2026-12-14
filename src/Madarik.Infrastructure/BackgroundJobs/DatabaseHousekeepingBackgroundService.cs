using System.Security.Cryptography;
using System.Text.Json;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Certificates;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.BackgroundJobs;

public sealed class DatabaseHousekeepingBackgroundService(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment hostEnvironment,
    IConfiguration configuration,
    Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dataProtection,
    TimeProvider clock,
    QuestPdfCertificateGenerator certificatePdfs,
    ILogger<DatabaseHousekeepingBackgroundService> logger) : BackgroundService
{
    private const int CertificateSweepBatch = 500;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    /// <summary>How long a sign-up may wait for activation before it is deleted and its address is free again.</summary>
    public static readonly TimeSpan UnconfirmedSignupLifetime = TimeSpan.FromDays(7);

    /// <summary>How long a decided instructor profile change request is kept after the decision.</summary>
    public static readonly TimeSpan ProfileChangeRetention = TimeSpan.FromDays(180);

    /// <summary>Archive files are kept this many days after they are written (Storage:AuditArchiveRetentionDays).</summary>
    public const int DefaultAuditArchiveRetentionDays = 365;

    private const string AuditArchivePattern = "audit-archive-*.json.protected";

    /// <summary>To decrypt an archive file: IDataProtectionProvider.CreateProtector(AuditArchivePurpose).Unprotect(bytes) with the site's own keys.</summary>
    public const string AuditArchivePurpose = "Madarik.AuditArchives.v1";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PerformHousekeepingAndColdArchivingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occurred during scheduled database housekeeping and audit archiving.");
            }

            // PDF files are on each server's disk: this runs on every server, outside the cleanup lock that only one server takes.
            try
            {
                using var scope = scopeFactory.CreateScope();
                var removed = await SweepCertificatePdfsAsync(
                    certificatePdfs, scope.ServiceProvider.GetRequiredService<AppDbContext>(), stoppingToken);
                if (removed > 0)
                    logger.LogInformation("Removed {Count} cached certificate PDFs whose certificate no longer verifies.", removed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occurred while sweeping cached certificate PDFs.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }

    /// <summary>
    /// Storage:AuditArchivePath (a permanent folder that is part of the backup). Without it: App_Data in Development, and no archiving elsewhere.
    /// </summary>
    private string? ResolveAuditArchiveDirectory()
    {
        var configured = configuration["Storage:AuditArchivePath"];
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured, hostEnvironment.ContentRootPath);

        return hostEnvironment.IsDevelopment()
            ? Path.Combine(hostEnvironment.ContentRootPath, "App_Data", "AuditArchives")
            : null;
    }

    private async Task PerformHousekeepingAndColdArchivingAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // The time is read once per run: a retried step computes the same cutoffs, so a retried archive batch reads the
        // same rows and rewrites the same (content-named) file instead of archiving them twice.
        var utcNow = clock.GetUtcNow().UtcDateTime;

        if (!dbContext.Database.IsSqlServer())
        {
            await RunHousekeepingAsync(dbContext, utcNow, async work => await work(), ct);
            return;
        }

        // Several servers: only one cleans in each step, otherwise every server would write an archive file for the same logs before deleting them.
        // Each step (one archive batch, then the other clean-ups) is its own transaction holding the lock, which the
        // transaction owns: a batch's deletes are committed with it instead of being held, and rolled back, with the whole
        // run. Another server that takes the lock between two batches reads only rows that are still there.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        Task<int?> InLockedTransaction(Func<Task<int>> work) => strategy.ExecuteAsync(async () =>
        {
            dbContext.ChangeTracker.Clear();   // a retried attempt starts clean
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            if (!await TryTakeHousekeepingLockAsync(dbContext, ct))
                return (int?)null;
            var done = await work();
            await transaction.CommitAsync(ct);
            return (int?)done;
        });

        await RunHousekeepingAsync(dbContext, utcNow, InLockedTransaction, ct);
    }

    /// <param name="step">Runs one unit of work in its own locked transaction; null = another server holds the lock.</param>
    private async Task RunHousekeepingAsync(AppDbContext dbContext, DateTime utcNow, Func<Func<Task<int>>, Task<int?>> step, CancellationToken ct)
    {
        var outboxCutoff = utcNow.AddDays(-30);
        var abandonedOrdersCutoff = utcNow.AddHours(-48);
        var chatRetentionCutoff = utcNow.AddDays(-90);
        var noticeRetentionCutoff = utcNow.AddDays(-UserNotice.RetentionDays);
        var auditArchiveCutoff = utcNow.AddDays(-180);
        var unconfirmedSignupCutoff = utcNow - UnconfirmedSignupLifetime;

        // 1. Cold storage archiving of audit logs older than 180 days before deleting them from the live table
        var archiveDir = ResolveAuditArchiveDirectory();
        var archived = await ArchiveOldAuditLogsAsync(dbContext, auditArchiveCutoff, archiveDir,
            dataProtection.CreateProtector(AuditArchivePurpose), logger, ct, step);
        if (archived is null)
        {
            logger.LogInformation("Housekeeping skipped: another server holds the lock.");
            return;
        }

        // 1b. Archives are kept for a year (Privacy: audit 180 days live, then the archive for 1 year), then deleted.
        if (archiveDir is not null)
        {
            var retentionDays = AuditArchiveRetentionDays(configuration);
            var expired = PruneAuditArchives(archiveDir, utcNow, retentionDays);
            if (expired > 0)
                logger.LogInformation("Deleted {Count} audit archive files older than {Days} days.", expired, retentionDays);
        }

        var profileChangeCutoff = utcNow - ProfileChangeRetention;
        var officialEmailCutoff = utcNow.AddDays(-OfficialEmail.RetentionDays);
        int purgedOutbox = 0, expiredOrders = 0, purgedChat = 0, purgedNotices = 0, expiredSignups = 0, purgedProfileChanges = 0;
        var cleaned = await step(async () =>
        {
            // 1c. Official emails: copy the final outbox state onto the record before step 2 purges the outbox row, then
            //     delete the records older than a year (with their encrypted bodies).
            _ = await SettleOfficialEmailStatusAsync(dbContext, ct);
            _ = await PurgeOldOfficialEmailsAsync(dbContext, officialEmailCutoff, ct);

            // 2. Delete processed outbox messages older than 30 days
            purgedOutbox = await dbContext.OutboxMessages
                .Where(o => o.ProcessedOnUtc != null && o.ProcessedOnUtc < outboxCutoff && !o.IsDeadLetter)
                .ExecuteDeleteAsync(ct);

            // Dead messages used to stay forever together with their activation/reset links. After 30 days there is no point in resending them.
            purgedOutbox += await dbContext.OutboxMessages
                .Where(o => o.IsDeadLetter && o.OccurredOnUtc < outboxCutoff)
                .ExecuteDeleteAsync(ct);

            // 3. Cancel pending orders that have not been paid for 48 hours
            expiredOrders = await dbContext.Orders
                .Where(o => o.Status == OrderStatus.Pending && o.CreatedAtUtc < abandonedOrdersCutoff)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(o => o.Status, OrderStatus.Failed)
                        // ExecuteUpdate bypasses the interceptor: we stamp the modification time and its actor explicitly.
                        .SetProperty(o => o.LastModifiedAtUtc, utcNow)
                        .SetProperty(o => o.LastModifiedBy, "system:housekeeping"),
                    ct);

            // 4. Trim chat messages older than 90 days
            purgedChat = await dbContext.CourseChatMessages
                .Where(m => m.CreatedAtUtc < chatRetentionCutoff)
                .ExecuteDeleteAsync(ct);

            // 5. Inbox notices older than 90 days
            purgedNotices = await dbContext.UserNotices
                .Where(n => n.CreatedAtUtc < noticeRetentionCutoff)
                .ExecuteDeleteAsync(ct);

            // 6. Sign-ups never activated within a week let go of their address
            expiredSignups = await ExpireUnconfirmedSignupsAsync(dbContext, unconfirmedSignupCutoff, ct);

            // 7. Decided (and withdrawn) instructor profile change requests, 180 days after the decision
            purgedProfileChanges = await PurgeDecidedProfileChangesAsync(dbContext, profileChangeCutoff, ct);
            return 0;
        });

        if (cleaned is not null && (purgedOutbox > 0 || expiredOrders > 0 || purgedChat > 0 || purgedNotices > 0 || expiredSignups > 0 || purgedProfileChanges > 0))
        {
            logger.LogInformation(
                "Housekeeping summary: OutboxPurged={Outbox}, OrdersExpired={Orders}, ChatTrimmed={Chat}, NoticesPurged={Notices}, UnconfirmedSignupsExpired={Signups}, ProfileChangesPurged={ProfileChanges}.",
                purgedOutbox,
                expiredOrders,
                purgedChat,
                purgedNotices,
                expiredSignups,
                purgedProfileChanges);
        }
    }

    /// <summary>
    /// Copies the final state of each queued official email's outbox row onto the record: processed = Sent, dead letter =
    /// Failed. Runs before the outbox purge, so a record never loses its outcome with the 30-day outbox row; a row still
    /// waiting or retrying leaves the record Queued. A record settled Failed whose dead letter an admin replayed ("Retry
    /// stuck mail") and the outbox then delivered becomes Sent. Returns the records settled.
    /// </summary>
    internal static async Task<int> SettleOfficialEmailStatusAsync(AppDbContext dbContext, CancellationToken ct)
    {
        var sent = await dbContext.OfficialEmails.IgnoreQueryFilters()
            .Where(m => m.Status != OfficialEmailStatus.Sent
                        && dbContext.OutboxMessages.Any(o => o.Id == m.OutboxMessageId && o.ProcessedOnUtc != null && !o.IsDeadLetter))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, OfficialEmailStatus.Sent), ct);
        var failed = await dbContext.OfficialEmails.IgnoreQueryFilters()
            .Where(m => m.Status == OfficialEmailStatus.Queued
                        && dbContext.OutboxMessages.Any(o => o.Id == m.OutboxMessageId && o.IsDeadLetter))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, OfficialEmailStatus.Failed), ct);
        return sent + failed;
    }

    /// <summary>Hard-deletes the official email records (erased ones included) sent before the cutoff.</summary>
    internal static async Task<int> PurgeOldOfficialEmailsAsync(AppDbContext dbContext, DateTime cutoff, CancellationToken ct)
        => await dbContext.OfficialEmails.IgnoreQueryFilters()
            .Where(m => m.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);

    /// <summary>
    /// Approved and rejected profile change requests are hard-deleted once the decision is older than the cutoff (the
    /// decision itself stays in the audit log); a withdrawn request (soft-deleted) goes the same time after it was
    /// withdrawn. Pending requests are never touched.
    /// </summary>
    internal static async Task<int> PurgeDecidedProfileChangesAsync(AppDbContext dbContext, DateTime cutoff, CancellationToken ct)
        => await dbContext.InstructorProfileChangeRequests.IgnoreQueryFilters()
            .Where(r => (r.Status != ProfileChangeStatus.Pending && r.ReviewedAtUtc != null && r.ReviewedAtUtc < cutoff)
                        || (r.IsDeleted && r.DeletedAtUtc != null && r.DeletedAtUtc < cutoff))
            .ExecuteDeleteAsync(ct);

    /// <summary>
    /// Deletes sign-ups never activated and older than <paramref name="cutoff"/>: anyone can sign up with any address, and
    /// such a record held it forever. Only records that can hold nothing else: a real password hash (an erased account
    /// has none, is also unconfirmed, and keeps its orders and enrolments), and no order, enrolment, instructor profile or
    /// teaching application an admin decided (those keys are Restrict, and such a record frees its address when its owner
    /// confirms an email change to it). A pending application (approval needs a confirmed mailbox, so it can never be
    /// approved) or a withdrawn one (soft-deleted by a takeover) goes first, in the same transaction: otherwise any
    /// application, even a withdrawn one, kept the sign-up holding its address forever. Roles, claims, logins and tokens
    /// go with the row (cascade).
    /// </summary>
    internal static async Task<int> ExpireUnconfirmedSignupsAsync(AppDbContext dbContext, DateTime cutoff, CancellationToken ct)
    {
        // Housekeeping on SQL Server already runs each step in its own locked transaction.
        if (dbContext.Database.CurrentTransaction is not null)
            return await DeleteExpiredSignupsAsync(dbContext, cutoff, ct);

        return await dbContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            var expired = await DeleteExpiredSignupsAsync(dbContext, cutoff, ct);
            await transaction.CommitAsync(ct);
            return expired;
        });
    }

    private static async Task<int> DeleteExpiredSignupsAsync(AppDbContext dbContext, DateTime cutoff, CancellationToken ct)
    {
        var locked = await LockExpiringSignupIds(dbContext, cutoff).ToListAsync(ct);
        if (locked.Count == 0)
            return 0;

        // Re-checked in full on the locked rows: a takeover that committed before the lock was granted has moved the
        // sign-up time forward, so its account no longer matches.
        var expiring = dbContext.Users
            .Where(u => locked.Contains(u.Id)
                        && !u.EmailConfirmed && u.PasswordHash != null && u.CreatedAtUtc < cutoff
                        && !dbContext.Orders.IgnoreQueryFilters().Any(o => o.StudentUserId == u.Id)
                        && !dbContext.Enrollments.IgnoreQueryFilters().Any(e => e.StudentUserId == u.Id)
                        && !dbContext.InstructorProfiles.IgnoreQueryFilters().Any(p => p.ApplicationUserId == u.Id)
                        && !dbContext.InstructorApplications.IgnoreQueryFilters().Any(a =>
                            a.ApplicantUserId == u.Id && !a.IsDeleted && a.Status != InstructorApplicationStatus.Pending));

        await dbContext.InstructorApplications.IgnoreQueryFilters()
            .Where(a => (a.IsDeleted || a.Status == InstructorApplicationStatus.Pending)
                        && expiring.Any(u => u.Id == a.ApplicantUserId))
            .ExecuteDeleteAsync(ct);
        return await expiring.ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// SEC-15: a takeover (a repeated sign-up or the owner's reset link) normally saves the account row before its teaching
    /// applications (EF's save order, not a documented contract), while this purge used to delete the applications first.
    /// On SQL Server the expiring account rows are now locked first with update locks held to the end of the transaction.
    /// INDEX(1) forces the clustered primary key, so the lock lands on the base row and not on an entry of the filtered
    /// unconfirmed-accounts index (which would invert the order against a takeover and could deadlock). Guaranteed: the purge
    /// holds the account row locks before touching applications, and only rows still expiring once locked are deleted. Not
    /// guaranteed: that no deadlock (1205) or refused save can happen; a loser is retried by EF's execution strategy.
    /// Other providers have no row locks.
    /// </summary>
    internal static IQueryable<string> LockExpiringSignupIds(AppDbContext dbContext, DateTime cutoff)
        => (dbContext.Database.IsSqlServer()
                ? dbContext.Users.FromSql(
                    $"SELECT * FROM [AspNetUsers] WITH (UPDLOCK, ROWLOCK, INDEX(1)) WHERE [EmailConfirmed] = CAST(0 AS bit) AND [PasswordHash] IS NOT NULL AND [CreatedAtUtc] < {cutoff}")
                : dbContext.Users.Where(u => !u.EmailConfirmed && u.PasswordHash != null && u.CreatedAtUtc < cutoff))
            .Select(u => u.Id);

    /// <summary>Storage:AuditArchiveRetentionDays, default 365, at least 1 day.</summary>
    internal static int AuditArchiveRetentionDays(IConfiguration configuration)
        => Math.Max(1, configuration.GetValue("Storage:AuditArchiveRetentionDays", DefaultAuditArchiveRetentionDays));

    /// <summary>
    /// Deletes archive files written more than <paramref name="retentionDays"/> days before <paramref name="nowUtc"/>
    /// (by the file's last write time: the archive is written once, a retried batch rewrites the same name). Only files
    /// named like an archive are touched. Returns how many were deleted.
    /// </summary>
    internal static int PruneAuditArchives(string archiveDirectory, DateTime nowUtc, int retentionDays)
    {
        if (!Directory.Exists(archiveDirectory))
            return 0;

        var cutoff = nowUtc.AddDays(-retentionDays);
        var deleted = 0;
        foreach (var file in new DirectoryInfo(archiveDirectory).EnumerateFiles(AuditArchivePattern))
        {
            if (file.LastWriteTimeUtc >= cutoff)
                continue;
            file.Delete();
            deleted++;
        }

        return deleted;
    }

    /// <summary>
    /// Deletes the old design files, and the file of every code the verify page can no longer find (refund, account deletion, or a cancellation done on another server).
    /// The condition is the same one VerifyCertificateQuery uses. Returns the number of code files deleted.
    /// </summary>
    internal static async Task<int> SweepCertificatePdfsAsync(
        QuestPdfCertificateGenerator generator, AppDbContext dbContext, CancellationToken ct)
    {
        var cachedCodes = generator.PruneOldLayoutsAndListCodes();
        var removed = 0;

        foreach (var batch in cachedCodes.Chunk(CertificateSweepBatch))
        {
            var verifiable = await dbContext.Enrollments
                .AsNoTracking()
                .Where(e => e.IsCompleted && e.Course != null && e.CertificateVerificationCode != null &&
                            batch.Contains(e.CertificateVerificationCode))
                .Select(e => e.CertificateVerificationCode!)
                .ToListAsync(ct);

            foreach (var code in batch.Except(verifiable, StringComparer.Ordinal))
            {
                generator.RemoveCachedPdf(code);
                removed++;
            }
        }

        return removed;
    }

    private const int AuditArchiveBatch = 1000;

    /// <summary>Up to this many batches per run (50,000 rows every 12 hours), so one run cannot hold the lock for ever.</summary>
    internal const int MaxAuditArchiveBatchesPerRun = 50;

    /// <summary>
    /// Archives (encrypted, one content-named file per batch) and deletes audit rows older than the cutoff, batch after
    /// batch until none are left or the per-run cap is reached. One batch per run drained only 2,000 rows a day, so a busy
    /// site kept emails and IP addresses in the live table past the 180 days. Each batch runs through
    /// <paramref name="step"/> (its own locked transaction on SQL Server), so its file and its deletes go together.
    /// Returns the number of rows archived, or null when another server held the lock before the first batch.
    /// </summary>
    internal static async Task<int?> ArchiveOldAuditLogsAsync(
        AppDbContext dbContext, DateTime cutoff, string? archiveDir, IDataProtector protector, ILogger logger, CancellationToken ct,
        Func<Func<Task<int>>, Task<int?>>? step = null)
    {
        step ??= async work => await work();
        var archived = 0;
        for (var batch = 0; batch < MaxAuditArchiveBatchesPerRun; batch++)
        {
            var count = await step(() => ArchiveOneBatchAsync(dbContext, cutoff, archiveDir, protector, logger, ct));
            if (count is null)
                return batch == 0 ? null : archived;
            archived += count.Value;
            if (count.Value < AuditArchiveBatch)
                break;
        }

        return archived;
    }

    /// <summary>One batch: the file, then the deletes. Returns the rows archived (0 = nothing to do, or no archive folder).</summary>
    private static async Task<int> ArchiveOneBatchAsync(
        AppDbContext dbContext, DateTime cutoff, string? archiveDir, IDataProtector protector, ILogger logger, CancellationToken ct)
    {
        var oldAuditLogs = await dbContext.AdminAuditLogs
            .AsNoTracking()
            .Where(a => a.OccurredAtUtc < cutoff)
            .OrderBy(a => a.OccurredAtUtc)
            .ThenBy(a => a.Id)
            .Take(AuditArchiveBatch)
            .ToListAsync(ct);
        if (oldAuditLogs.Count == 0)
            return 0;

        if (archiveDir is null)
        {
            // Without a permanent folder, the archive file is lost with the container after the rows are deleted: we keep the logs in the table instead of losing them.
            logger.LogWarning(
                "Audit logs are older than 180 days but Storage:AuditArchivePath is not set; they stay in the database.");
            return 0;
        }

        Directory.CreateDirectory(archiveDir);
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(oldAuditLogs, new JsonSerializerOptions { WriteIndented = true });
        var sha256Hex = Convert.ToHexString(SHA256.HashData(jsonBytes));
        // The name comes from the content of the batch, not from the time: retrying the transaction (ExecutionStrategy) overwrites the same file
        // instead of writing a second, duplicate archive of the same logs.
        var fileName = $"audit-archive-{oldAuditLogs[0].OccurredAtUtc:yyyyMMdd}-{sha256Hex[..16]}.json.protected";
        // The logs contain users' emails and IP addresses: the file is encrypted with the Data Protection keys (decrypted with AuditArchivePurpose).
        await File.WriteAllBytesAsync(Path.Combine(archiveDir, fileName), protector.Protect(jsonBytes), ct);

        var archivedIds = oldAuditLogs.Select(a => a.Id).ToList();
        await dbContext.AdminAuditLogs.Where(a => archivedIds.Contains(a.Id)).ExecuteDeleteAsync(ct);

        logger.LogInformation("Archived {Count} audit logs to immutable cold storage ({FileName}).", oldAuditLogs.Count, fileName);
        return oldAuditLogs.Count;
    }

    private static async Task<bool> TryTakeHousekeepingLockAsync(AppDbContext dbContext, CancellationToken ct)
    {
        // 0 or 1 = the lock was taken; negative = another server holds it (LockTimeout = 0, so no waiting).
        var status = await dbContext.Database
            .SqlQueryRaw<int>("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'madarik:housekeeping', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; SELECT @r AS [Value];")
            .ToListAsync(ct);
        return status is [>= 0];
    }
}
