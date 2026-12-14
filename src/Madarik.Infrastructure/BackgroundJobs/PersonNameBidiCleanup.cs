using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.BackgroundJobs;

/// <summary>
/// Once per database: removes bidi embedding, override and isolate controls (U+202A-U+202E, U+2066-U+2069) and the
/// direction marks (U+200E, U+200F, U+061C) from person names
/// saved before the forms refused them (SEC-04): account, instructor profile and instructor application names, the names on
/// contact messages and blog comments, and the copies of a name in enrolments (the certificate name), reviews, lesson questions
/// and answers, lounge messages and final-project submissions (none of these columns is encrypted). Each update only applies
/// while the row still holds the names read during the scan, so a name edited meanwhile keeps the edit; such a run writes no
/// marker and the next start checks again. A complete run writes a "system" AdminAuditLog row (<see cref="MarkerTarget"/>,
/// <see cref="MarkerAction"/>, which carries <see cref="ContentRules.BidiControlSetVersion"/>) and later starts stop at it; when the
/// refused character set changes the marker no longer matches and the job runs once more. If the marker row is ever archived away
/// the job also runs once more, which is harmless because a clean name is never written. An issued certificate whose name was cleaned gets its own "system" row
/// (<see cref="CertificateNameAction"/>, the enrolment id only), saved right after its update, and this server's cached PDF
/// of it is deleted. Waits for pending migrations; runs only on SQL Server and SQLite, where a binary collation is known. Rows are updated with
/// ExecuteUpdate, so the audit fields and IEditVersioned.EditVersion stay as they are and an edit form open on a cleaned row is
/// not rejected. Only the number of changed rows is logged, never a name.
/// </summary>
public sealed class PersonNameBidiCleanup(IServiceScopeFactory scopeFactory, ILogger<PersonNameBidiCleanup> logger) : BackgroundService
{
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
            logger.LogError(ex, "Removing bidi controls from stored names failed; it will be retried on the next start.");
        }
    }

    /// <returns>The number of rows changed.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (await BinaryCollationIfDueAsync(db, ct) is not { } binary)
            return 0;

        var (changed, missed) = await CleanTablesAsync(db, binary, scope.ServiceProvider.GetService<ICertificatePdfGenerator>(), ct);
        await FinishAsync(scope.ServiceProvider, db, changed, missed, ct);
        return changed;
    }

    /// <summary>
    /// The binary collation of the guard, or null when the job has nothing to do here: an unknown provider, pending
    /// migrations or the marker of a complete run.
    /// </summary>
    private async Task<string?> BinaryCollationIfDueAsync(AppDbContext db, CancellationToken ct)
    {
        var binary = BinaryCollation(db.Database.ProviderName);
        if (binary is null)
        {
            // A guessed collation could compare case-insensitively and overwrite a concurrent edit, so the job does not run.
            logger.LogWarning("Stored names are not checked for bidi controls: no binary collation is known for this database provider.");
            return null;
        }

        if (db.Database.IsSqlServer() && (await db.Database.GetPendingMigrationsAsync(ct)).Any())
        {
            logger.LogWarning("Pending migrations: stored names are checked for bidi controls once they are applied.");
            return null;
        }

        // Each name table is read in full (filtering in SQL depends on the collation's handling of these characters), so it
        // runs once: the validators refuse new controls, and the marker row stops every later start.
        if (await db.AdminAuditLogs.IgnoreQueryFilters().AnyAsync(l => l.TargetEntity == MarkerTarget && l.ActionName == MarkerAction, ct))
            return null;

        return binary;
    }

    /// <summary>
    /// The guard compares the names read during the scan in binary: the default collation ignores case and may ignore these
    /// very characters, so a concurrent edit could otherwise look unchanged and be overwritten. Null for any other provider.
    /// </summary>
    internal static string? BinaryCollation(string? providerName) => providerName switch
    {
        "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",
        "Microsoft.EntityFrameworkCore.Sqlite" => "BINARY",
        _ => null
    };

    private static async Task<(int Changed, int Missed)> CleanTablesAsync(
        AppDbContext db, string binary, ICertificatePdfGenerator? certificates, CancellationToken ct)
    {
        var changed = 0;
        var missed = 0;
        bool Tally(int rows)
        {
            if (rows == 0)
                missed++;
            changed += rows;
            return rows > 0;
        }

        var users = await db.Users.AsNoTracking()
            .Select(u => new { u.Id, u.FullNameEn, u.FullNameAr, u.DisplayName })
            .AsAsyncEnumerable().Where(u => HasControls(u.FullNameEn, u.FullNameAr, u.DisplayName)).ToListAsync(ct);
        foreach (var u in users)
            Tally(await db.Users.Where(x => x.Id == u.Id
                    && EF.Functions.Collate(x.FullNameEn, binary) == u.FullNameEn
                    && EF.Functions.Collate(x.FullNameAr, binary) == u.FullNameAr
                    && EF.Functions.Collate(x.DisplayName, binary) == u.DisplayName)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.FullNameEn, Clean(u.FullNameEn))
                    .SetProperty(x => x.FullNameAr, Clean(u.FullNameAr))
                    .SetProperty(x => x.DisplayName, Clean(u.DisplayName)), ct));

        var profiles = await db.InstructorProfiles.IgnoreQueryFilters().AsNoTracking()
            .Select(p => new { p.Id, p.FullNameEn, p.FullNameAr })
            .AsAsyncEnumerable().Where(p => HasControls(p.FullNameEn, p.FullNameAr)).ToListAsync(ct);
        foreach (var p in profiles)
            Tally(await db.InstructorProfiles.IgnoreQueryFilters().Where(x => x.Id == p.Id
                    && EF.Functions.Collate(x.FullNameEn, binary) == p.FullNameEn
                    && EF.Functions.Collate(x.FullNameAr, binary) == p.FullNameAr)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.FullNameEn, Clean(p.FullNameEn))
                    .SetProperty(x => x.FullNameAr, Clean(p.FullNameAr)), ct));

        var applications = await db.InstructorApplications.IgnoreQueryFilters().AsNoTracking()
            .Select(a => new { a.Id, a.FullNameEn, a.FullNameAr })
            .AsAsyncEnumerable().Where(a => HasControls(a.FullNameEn, a.FullNameAr)).ToListAsync(ct);
        foreach (var a in applications)
            Tally(await db.InstructorApplications.IgnoreQueryFilters().Where(x => x.Id == a.Id
                    && EF.Functions.Collate(x.FullNameEn, binary) == a.FullNameEn
                    && EF.Functions.Collate(x.FullNameAr, binary) == a.FullNameAr)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.FullNameEn, Clean(a.FullNameEn))
                    .SetProperty(x => x.FullNameAr, Clean(a.FullNameAr)), ct));

        var contacts = await db.ContactMessages.IgnoreQueryFilters().AsNoTracking()
            .Select(m => new { m.Id, m.FullName })
            .AsAsyncEnumerable().Where(m => HasControls(m.FullName)).ToListAsync(ct);
        foreach (var m in contacts)
            Tally(await db.ContactMessages.IgnoreQueryFilters()
                .Where(x => x.Id == m.Id && EF.Functions.Collate(x.FullName, binary) == m.FullName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FullName, Clean(m.FullName)), ct));

        var comments = await db.BlogComments.IgnoreQueryFilters().AsNoTracking()
            .Select(c => new { c.Id, c.AuthorName })
            .AsAsyncEnumerable().Where(c => HasControls(c.AuthorName)).ToListAsync(ct);
        foreach (var c in comments)
            Tally(await db.BlogComments.IgnoreQueryFilters()
                .Where(x => x.Id == c.Id && EF.Functions.Collate(x.AuthorName, binary) == c.AuthorName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthorName, Clean(c.AuthorName)), ct));

        // Copies of a name written into other rows; Enrollment's is the name printed on the certificate.
        var enrollments = await db.Enrollments.IgnoreQueryFilters().AsNoTracking()
            .Select(e => new { e.Id, e.StudentDisplayNameEn, e.StudentDisplayNameAr, e.IsCompleted, e.CertificateVerificationCode })
            .AsAsyncEnumerable().Where(e => HasControls(e.StudentDisplayNameEn, e.StudentDisplayNameAr)).ToListAsync(ct);
        foreach (var e in enrollments)
        {
            var cleaned = Tally(await db.Enrollments.IgnoreQueryFilters().Where(x => x.Id == e.Id
                    && EF.Functions.Collate(x.StudentDisplayNameEn, binary) == e.StudentDisplayNameEn
                    && EF.Functions.Collate(x.StudentDisplayNameAr, binary) == e.StudentDisplayNameAr)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.StudentDisplayNameEn, Clean(e.StudentDisplayNameEn))
                    .SetProperty(x => x.StudentDisplayNameAr, Clean(e.StudentDisplayNameAr)), ct));

            if (cleaned && e.IsCompleted)
            {
                // This server's PDF still prints the old name; the code stays in memory and is never logged.
                if (e.CertificateVerificationCode is { } code)
                    certificates?.RemoveCachedPdf(code);

                // An issued certificate now shows a different name: one trace per certificate, by enrolment id only (never
                // the name or the certificate code, which names the person). Saved at once, even when the run is being
                // stopped: the name is already changed, so a stop or a crash later in the run must not lose its trace.
                db.AdminAuditLogs.Add(new AdminAuditLog("system", "system", CertificateNameAction, nameof(Enrollment), e.Id.ToString(),
                    string.Empty, "system"));
                await db.SaveChangesAsync(CancellationToken.None);
            }
        }

        var reviews = await db.CourseReviews.IgnoreQueryFilters().AsNoTracking()
            .Select(r => new { r.Id, r.ReviewerName })
            .AsAsyncEnumerable().Where(r => HasControls(r.ReviewerName)).ToListAsync(ct);
        foreach (var r in reviews)
            Tally(await db.CourseReviews.IgnoreQueryFilters()
                .Where(x => x.Id == r.Id && EF.Functions.Collate(x.ReviewerName, binary) == r.ReviewerName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReviewerName, Clean(r.ReviewerName)), ct));

        var questions = await db.LectureQuestions.IgnoreQueryFilters().AsNoTracking()
            .Select(q => new { q.Id, q.AuthorName })
            .AsAsyncEnumerable().Where(q => HasControls(q.AuthorName)).ToListAsync(ct);
        foreach (var q in questions)
            Tally(await db.LectureQuestions.IgnoreQueryFilters()
                .Where(x => x.Id == q.Id && EF.Functions.Collate(x.AuthorName, binary) == q.AuthorName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthorName, Clean(q.AuthorName)), ct));

        var answers = await db.LectureAnswers.IgnoreQueryFilters().AsNoTracking()
            .Select(a => new { a.Id, a.AuthorName })
            .AsAsyncEnumerable().Where(a => HasControls(a.AuthorName)).ToListAsync(ct);
        foreach (var a in answers)
            Tally(await db.LectureAnswers.IgnoreQueryFilters()
                .Where(x => x.Id == a.Id && EF.Functions.Collate(x.AuthorName, binary) == a.AuthorName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AuthorName, Clean(a.AuthorName)), ct));

        var chat = await db.CourseChatMessages.IgnoreQueryFilters().AsNoTracking()
            .Select(m => new { m.Id, m.SenderName })
            .AsAsyncEnumerable().Where(m => HasControls(m.SenderName)).ToListAsync(ct);
        foreach (var m in chat)
            Tally(await db.CourseChatMessages.IgnoreQueryFilters()
                .Where(x => x.Id == m.Id && EF.Functions.Collate(x.SenderName, binary) == m.SenderName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.SenderName, Clean(m.SenderName)), ct));

        var submissions = await db.ProjectSubmissions.IgnoreQueryFilters().AsNoTracking()
            .Select(p => new { p.Id, p.StudentName })
            .AsAsyncEnumerable().Where(p => HasControls(p.StudentName)).ToListAsync(ct);
        foreach (var p in submissions)
            Tally(await db.ProjectSubmissions.IgnoreQueryFilters()
                .Where(x => x.Id == p.Id && EF.Functions.Collate(x.StudentName, binary) == p.StudentName)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.StudentName, Clean(p.StudentName)), ct));

        return (changed, missed);
    }

    /// <summary>Writes the marker after a complete run and clears the public cache when names changed.</summary>
    private async Task FinishAsync(IServiceProvider services, AppDbContext db, int changed, int missed, CancellationToken ct)
    {
        // A row edited (or deleted) since the scan was left alone: no marker, so the next start reads the tables again.
        if (missed == 0)
        {
            db.AdminAuditLogs.Add(new AdminAuditLog("system", "system", MarkerAction, MarkerTarget, string.Empty,
                $"{changed} rows changed", "system"));
            await db.SaveChangesAsync(ct);
        }
        else
            logger.LogInformation("{Rows} name rows changed while bidi controls were being removed; they are checked again on the next start.", missed);

        if (changed > 0)
        {
            logger.LogInformation("Removed bidi controls from stored names: {Rows} rows changed.", changed);
            // Pages stored for visitors (reviews, instructors, comments) still show the old names. The change is committed:
            // a failure to clear is logged, and those pages are stale until their cache time ends.
            try
            {
                if (services.GetService<IPublicCacheInvalidator>() is { } invalidator)
                    await invalidator.InvalidatePublicAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Clearing the public cache after removing bidi controls from names failed.");
            }
        }
    }

    public const string MarkerTarget = nameof(PersonNameBidiCleanup);
    // The marker names the refused character set it was written for (ContentRules.BidiControlSetVersion), so a database whose
    // run finished for an older set runs once more when the set changes and not again until it does. Earlier rows (the
    // unversioned one and ".v2") never match, stay in the log, and AuditDisplay still names them.
    public static readonly string MarkerAction = "PersonNames.BidiControlsRemoved.set-" + ContentRules.BidiControlSetVersion;
    public const string LegacyMarkerAction = "PersonNames.BidiControlsRemoved";
    public const string LegacyV2MarkerAction = "PersonNames.BidiControlsRemoved.v2";
    public const string CertificateNameAction = "Enrollment.CertificateNameBidiControlsRemoved";

    private static bool HasControls(params string?[] names) => !names.All(ContentRules.HasNoBidiControls);

    private static string Clean(string name) => string.IsNullOrEmpty(name) ? name : ContentRules.WithoutBidiControls(name);
}
