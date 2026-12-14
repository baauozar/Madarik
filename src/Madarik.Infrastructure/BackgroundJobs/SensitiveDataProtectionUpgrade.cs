using Madarik.Domain.Common;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.BackgroundJobs;

/// <summary>
/// Once at every startup: encrypts what was left as plain text from before encryption was enabled: Identity tokens (the authenticator key
/// and recovery codes) and the personal data columns (ProtectedPersonalData). It does nothing if there are migrations not yet applied
/// (the columns are not yet wide enough for the encrypted text). Safe to repeat: encrypted values are not touched.
/// </summary>
public sealed class SensitiveDataProtectionUpgrade(
    IServiceScopeFactory scopeFactory,
    IDataProtectionProvider dataProtection,
    ILogger<SensitiveDataProtectionUpgrade> logger) : BackgroundService
{
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            await RunAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Encrypting legacy sensitive data failed; it will be retried on the next start.");
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // SQL Server: migrations are applied manually in production. (SQLite tests build the database with EnsureCreated, with no migrations history.)
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.Ordinal) == true &&
            (await db.Database.GetPendingMigrationsAsync(ct)).Any())
        {
            logger.LogWarning("Pending migrations: legacy sensitive data stays unencrypted until they are applied.");
            return;
        }

        var tokens = await ProtectUserTokensAsync(db, ct);
        // Constants, so no interpolation can ever reach SqlQueryRaw.
        // An erased message keeps empty values (empty stays empty when protected): it is not legacy plaintext, and
        // matching it rewrote every erased row on every start and reported it as newly encrypted.
        const string legacyContactsSql = "SELECT \"Id\" AS \"Value\" FROM \"ContactMessages\" WHERE (\"Phone\" <> '' AND \"Phone\" NOT LIKE 'pd1:%') OR (\"Message\" <> '' AND \"Message\" NOT LIKE 'pd1:%')";
        const string legacyOutboxSql = "SELECT \"Id\" AS \"Value\" FROM \"OutboxMessages\" WHERE \"ContentJson\" <> '' AND \"ContentJson\" NOT LIKE 'pd1:%'";

        var contacts = await ReprotectAsync(db, db.ContactMessages, legacyContactsSql,
            e => { db.Entry(e).Property(x => x.Phone).IsModified = true; db.Entry(e).Property(x => x.Message).IsModified = true; }, ct);

        var outbox = await ReprotectAsync(db, db.OutboxMessages, legacyOutboxSql,
            e => db.Entry(e).Property(x => x.ContentJson).IsModified = true, ct);

        if (tokens + contacts + outbox > 0)
            logger.LogInformation("Encrypted legacy sensitive data: UserTokens={Tokens}, ContactMessages={Contacts}, OutboxMessages={Outbox}.",
                tokens, contacts, outbox);
    }

    private async Task<int> ProtectUserTokensAsync(AppDbContext db, CancellationToken ct)
    {
        var protector = dataProtection.CreateProtector(ProtectedUserStore.Purpose);
        var total = 0;
        while (true)
        {
            var batch = await db.UserTokens
                .Where(t => t.Value != null && t.Value != "" && !t.Value.StartsWith(ProtectedUserStore.Prefix))
                .OrderBy(t => t.UserId).ThenBy(t => t.LoginProvider).ThenBy(t => t.Name) // stable batches (EF warns on Take without OrderBy)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0)
                return total;

            foreach (var token in batch)
                token.Value = ProtectedUserStore.Protect(protector, token.Value);
            await db.SaveChangesAsync(ct);
            total += batch.Count;
        }
    }

    /// <summary>
    /// An encrypted column cannot be filtered on from LINQ (the converter encrypts the comparison value too), so the old rows are found with raw SQL,
    /// then loaded (the converter returns the old text as it is) and marked as modified, so the converter writes them encrypted.
    /// </summary>
    private static async Task<int> ReprotectAsync<T>(AppDbContext db, DbSet<T> set, string legacyIdsSql, Action<T> markModified, CancellationToken ct)
        where T : BaseEntity
    {
        var ids = await db.Database.SqlQueryRaw<Guid>(legacyIdsSql).ToListAsync(ct);
        foreach (var chunk in ids.Chunk(BatchSize))
        {
            var rows = await set.IgnoreQueryFilters().Where(e => chunk.Contains(e.Id)).ToListAsync(ct);
            rows.ForEach(markModified);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        return ids.Count;
    }
}
