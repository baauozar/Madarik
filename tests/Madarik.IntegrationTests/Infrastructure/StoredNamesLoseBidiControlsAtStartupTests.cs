using System.Data.Common;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Certificates;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Names saved before the forms refused bidi controls (SEC-04), and their copies in other rows, are cleaned once: the control is
/// removed, the rest of the name stays, clean rows are not written, an open edit form on a cleaned instructor profile is not
/// rejected, a name edited during the run keeps the edit, an issued certificate leaves a trace, the public cache is cleared, and
/// later starts stop at the marker.
/// </summary>
public sealed class StoredNamesLoseBidiControlsAtStartupTests
{
    private const string Rlo = "‮";

    private static PersonNameBidiCleanup Cleanup(Func<AppDbContext> context, IPublicCacheInvalidator? invalidator = null,
        ICertificatePdfGenerator? certificates = null)
    {
        var services = new ServiceCollection().AddScoped(_ => context());
        if (invalidator is not null)
            services.AddSingleton(invalidator);
        if (certificates is not null)
            services.AddSingleton(certificates);
        return new PersonNameBidiCleanup(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PersonNameBidiCleanup>.Instance);
    }

    private static Course NewCourse(Category category, InstructorProfile profile, string slug) =>
        new("Course", "دورة", slug, "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Published);

    private static Task<bool> MarkerWrittenAsync(AppDbContext db) => db.AdminAuditLogs.AnyAsync(l =>
        l.TargetEntity == PersonNameBidiCleanup.MarkerTarget && l.ActionName == PersonNameBidiCleanup.MarkerAction);

    [Fact]
    public async Task ANameHoldingARightToLeftOverride_IsCleaned_AndLaterStartsSkipTheJob()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid profileId, contactId, enrollmentId, editVersion;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser
            {
                Id = "u1",
                UserName = "u1@test",
                Email = "u1@test",
                FullNameEn = $"Sara{Rlo}Ali",
                FullNameAr = "سارة علي",
                DisplayName = $"Sara{Rlo}Ali"
            });
            db.Users.Add(new ApplicationUser { Id = "u2", UserName = "u2@test", Email = "u2@test", FullNameEn = "Omar Saleh" });
            var profile = new InstructorProfile($"Lina{Rlo}Haddad", $"لينا{Rlo}حداد", "Engineer", "مهندسة", "Bio", "Bio", "", "", null);
            var contact = new ContactMessage($"Visitor{Rlo}Name", "", "visitor@example.test", "Hi", "A question about courses");
            var category = new Category("Engineering", "الهندسة", "engineering");
            var course = NewCourse(category, profile, "course");
            // A copy of the name: the one printed on the certificate
            var enrollment = new Enrollment("u1", course.Id, $"Sara{Rlo}Ali", $"سارة{Rlo}علي");
            db.AddRange(profile, contact, category, course, enrollment);
            await db.SaveChangesAsync();
            (profileId, contactId, enrollmentId, editVersion) = (profile.Id, contact.Id, enrollment.Id, profile.EditVersion);
        }

        var cleanup = Cleanup(database.NewContext);

        Assert.Equal(4, await cleanup.RunAsync(default));

        // One successful run is enough (the validators refuse new controls): later starts stop at the marker without reading.
        Guid lateId;
        await using (var db = database.NewContext())
        {
            var late = new ContactMessage($"Late{Rlo}Visitor", "", "late@example.test", "Hi", "Another question");
            db.ContactMessages.Add(late);
            await db.SaveChangesAsync();
            lateId = late.Id;
        }
        Assert.Equal(0, await cleanup.RunAsync(default));

        await using var check = database.NewContext();
        Assert.Equal(1, await check.AdminAuditLogs.CountAsync(l =>
            l.TargetEntity == PersonNameBidiCleanup.MarkerTarget && l.ActionName == PersonNameBidiCleanup.MarkerAction));
        Assert.Equal($"Late{Rlo}Visitor", (await check.ContactMessages.AsNoTracking().SingleAsync(m => m.Id == lateId)).FullName);
        var certificateName = await check.Enrollments.AsNoTracking().SingleAsync(e => e.Id == enrollmentId);
        Assert.Equal("SaraAli", certificateName.StudentDisplayNameEn);
        Assert.Equal("سارةعلي", certificateName.StudentDisplayNameAr);

        var user = await check.Users.AsNoTracking().SingleAsync(u => u.Id == "u1");
        Assert.Equal("SaraAli", user.FullNameEn);
        Assert.Equal("SaraAli", user.DisplayName);
        Assert.Equal("سارة علي", user.FullNameAr);
        Assert.Equal("Omar Saleh", (await check.Users.AsNoTracking().SingleAsync(u => u.Id == "u2")).FullNameEn);

        var cleaned = await check.InstructorProfiles.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.Id == profileId);
        Assert.Equal("LinaHaddad", cleaned.FullNameEn);
        Assert.Equal("ليناحداد", cleaned.FullNameAr);
        Assert.Equal(editVersion, cleaned.EditVersion);
        Assert.Null(cleaned.LastModifiedAtUtc);

        Assert.Equal("VisitorName", (await check.ContactMessages.IgnoreQueryFilters().AsNoTracking().SingleAsync(m => m.Id == contactId)).FullName);
    }

    /// <summary>
    /// The account is saved between the scan and the update: the update finds other names in the row and leaves it, the run
    /// writes no marker, and the next start cleans what the edit left (the display name) without touching the edited name.
    /// </summary>
    [Fact]
    public async Task ANameEditedWhileTheCleanupRuns_IsNotOverwritten()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser
            {
                Id = "u1",
                UserName = "u1@test",
                Email = "u1@test",
                FullNameEn = $"sara{Rlo}ali",
                FullNameAr = "سارة علي",
                DisplayName = $"sara{Rlo}ali"
            });
            await db.SaveChangesAsync();
        }

        // Only the letter case changes, so a case-insensitive guard would see the same name and overwrite it.
        var edit = new EditBeforeTheFirstUpdate(async () =>
        {
            await using var other = database.NewContext();
            return await other.Users.Where(u => u.Id == "u1").ExecuteUpdateAsync(s => s.SetProperty(u => u.FullNameEn, $"SARA{Rlo}ALI"));
        });
        var cleanup = Cleanup(() => database.NewContext(edit));

        Assert.Equal(0, await cleanup.RunAsync(default));
        await using (var check = database.NewContext())
        {
            Assert.Equal($"SARA{Rlo}ALI", (await check.Users.AsNoTracking().SingleAsync(u => u.Id == "u1")).FullNameEn);
            Assert.False(await MarkerWrittenAsync(check));
        }

        Assert.Equal(1, await cleanup.RunAsync(default));
        await using (var check = database.NewContext())
        {
            var user = await check.Users.AsNoTracking().SingleAsync(u => u.Id == "u1");
            Assert.Equal("SARAALI", user.FullNameEn);
            Assert.Equal("saraali", user.DisplayName);
            Assert.True(await MarkerWrittenAsync(check));
        }
    }

    /// <summary>Runs a competing save just before the job's first UPDATE reaches the database.</summary>
    private sealed class EditBeforeTheFirstUpdate(Func<Task<int>> edit) : DbCommandInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done && command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                _done = true;
                await edit();
            }
            return result;
        }
    }

    [Fact]
    public async Task ACleanedIssuedCertificateName_LeavesAnAuditRowWithTheEnrollmentIdOnly()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid issuedId;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test", FullNameEn = "Sara Ali" });
            db.Users.Add(new ApplicationUser { Id = "u2", UserName = "u2@test", Email = "u2@test", FullNameEn = "Sara Omar" });
            var profile = new InstructorProfile("Lina Haddad", "لينا حداد", "Engineer", "مهندسة", "Bio", "Bio", "", "", null);
            var category = new Category("Engineering", "الهندسة", "engineering");
            var course = NewCourse(category, profile, "course");
            var issued = new Enrollment("u1", course.Id, $"Sara{Rlo}Ali", "سارة علي");
            issued.MarkCompleted(TestClock.NowUtc, "CERTCODE0042");
            var inProgress = new Enrollment("u2", course.Id, $"Sara{Rlo}Omar", "سارة عمر");
            db.AddRange(profile, category, course, issued, inProgress);
            await db.SaveChangesAsync();
            issuedId = issued.Id;
        }

        Assert.Equal(2, await Cleanup(database.NewContext).RunAsync(default));

        await using var check = database.NewContext();
        var trace = Assert.Single(await check.AdminAuditLogs.AsNoTracking()
            .Where(l => l.ActionName == PersonNameBidiCleanup.CertificateNameAction).ToListAsync());
        Assert.Equal(nameof(Enrollment), trace.TargetEntity);
        Assert.Equal(issuedId.ToString(), trace.TargetId);
        Assert.Equal(string.Empty, trace.Details);
        Assert.Equal("system", trace.AdminUserId);
        var everyRow = await check.AdminAuditLogs.AsNoTracking().ToListAsync();
        Assert.All(everyRow, l => Assert.DoesNotContain("CERTCODE0042", l.Details + l.TargetId, StringComparison.Ordinal));
        Assert.All(everyRow, l => Assert.DoesNotContain("Sara", l.Details + l.TargetId, StringComparison.Ordinal));
    }

    /// <summary>
    /// The run stops (here a failing update of a later table) after an issued certificate's name was changed: the trace of
    /// that change is already saved, and no marker is written, so the next start reads the tables again.
    /// </summary>
    [Fact]
    public async Task ACleanupStoppedAfterACertificateUpdate_StillLeavesItsAuditRow()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid issuedId;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test", FullNameEn = "Sara Ali" });
            var profile = new InstructorProfile("Lina Haddad", "لينا حداد", "Engineer", "مهندسة", "Bio", "Bio", "", "", null);
            var category = new Category("Engineering", "الهندسة", "engineering");
            var course = NewCourse(category, profile, "course");
            var issued = new Enrollment("u1", course.Id, $"Sara{Rlo}Ali", "سارة علي");
            issued.MarkCompleted(TestClock.NowUtc, "CERTCODE0042");
            var review = new CourseReview(course.Id, $"Sara{Rlo}Ali", null, "A clear course.", 5, "u1");
            db.AddRange(profile, category, course, issued, review);
            await db.SaveChangesAsync();
            issuedId = issued.Id;
        }

        var crash = new FailOnUpdateOf("CourseReviews");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Cleanup(() => database.NewContext(crash)).RunAsync(default));

        await using var check = database.NewContext();
        var trace = Assert.Single(await check.AdminAuditLogs.AsNoTracking()
            .Where(l => l.ActionName == PersonNameBidiCleanup.CertificateNameAction).ToListAsync());
        Assert.Equal(issuedId.ToString(), trace.TargetId);
        Assert.Equal("SaraAli", (await check.Enrollments.AsNoTracking().SingleAsync(e => e.Id == issuedId)).StudentDisplayNameEn);
        Assert.False(await MarkerWrittenAsync(check));
    }

    /// <summary>Fails the UPDATE of one table, as a crash in the middle of the run would.</summary>
    private sealed class FailOnUpdateOf(string table) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var text = command.CommandText.TrimStart();
            if (text.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) && text.Contains(table, StringComparison.Ordinal))
                throw new InvalidOperationException("The server stopped.");
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// A PDF drawn on this server with the old name is deleted when the name on the issued certificate is cleaned, so the
    /// next download draws it again with the clean name instead of serving the stored file.
    /// </summary>
    [Fact]
    public async Task APdfDrawnBeforeTheNameCleanup_IsNotServedAfterIt()
    {
        const string code = "CERTCODE0042";
        var root = Path.Combine(Path.GetTempPath(), "madarik-bidi-" + Guid.NewGuid().ToString("N"));
        try
        {
            var generator = new QuestPdfCertificateGenerator(new HostingEnvironment { ContentRootPath = root }, TestClock.New());
            var cacheDir = Path.Combine(root, "App_Data", "certificates");
            await generator.GetOrGenerateCertificatePdfAsync(new CertificateVerificationDto(true, code, $"Sara{Rlo}Ali", "سارة علي",
                "Course", "دورة", TestClock.NowUtc, $"https://madarik.example/verify/{code}"), _ => Task.FromResult(true));
            Assert.NotEmpty(Directory.EnumerateFiles(cacheDir, $"{code}.*"));

            await using var database = await SqliteTestDatabase.CreateAsync();
            await using (var db = database.NewContext())
            {
                db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test", FullNameEn = "Sara Ali" });
                var profile = new InstructorProfile("Lina Haddad", "لينا حداد", "Engineer", "مهندسة", "Bio", "Bio", "", "", null);
                var category = new Category("Engineering", "الهندسة", "engineering");
                var course = NewCourse(category, profile, "course");
                var issued = new Enrollment("u1", course.Id, $"Sara{Rlo}Ali", "سارة علي");
                issued.MarkCompleted(TestClock.NowUtc, code);
                db.AddRange(profile, category, course, issued);
                await db.SaveChangesAsync();
            }

            Assert.Equal(1, await Cleanup(database.NewContext, certificates: generator).RunAsync(default));

            Assert.Empty(Directory.EnumerateFiles(cacheDir, $"{code}.*"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// SEC-19: a database marked by a run from before the direction marks joined the set still holds them; the versioned marker
    /// makes the job run once more, and the second run's own marker stops the start after it.
    /// </summary>
    [Fact]
    public async Task CleanupMarkerFromBeforeDirectionMarks_RunsAgainAndStripsRlm()
    {
        var rlm = ((char)0x200F).ToString();
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.AdminAuditLogs.Add(new AdminAuditLog("system", "system", PersonNameBidiCleanup.LegacyMarkerAction,
                PersonNameBidiCleanup.MarkerTarget, string.Empty, "0 rows changed", "system"));
            db.ContactMessages.Add(new ContactMessage($"Visitor{rlm}Name", "", "visitor@example.test", "Hi", "A question about courses"));
            await db.SaveChangesAsync();
        }

        var cleanup = Cleanup(database.NewContext);
        Assert.Equal(1, await cleanup.RunAsync(default));
        Assert.Equal(0, await cleanup.RunAsync(default));

        await using var check = database.NewContext();
        Assert.Equal("VisitorName", (await check.ContactMessages.AsNoTracking().SingleAsync()).FullName);
        Assert.True(await MarkerWrittenAsync(check));
    }

    /// <summary>
    /// The marker names the refused character set: an older marker (".v2", written for a smaller set) runs the job once more,
    /// the run's own marker stops the start after it, and a database already at the current set is left alone.
    /// </summary>
    [Fact]
    public async Task MarkerForAnOlderCharacterSet_RunsOnceMore_AndTheCurrentMarkerStopsLaterStarts()
    {
        var lrm = ((char)0x200E).ToString();
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.AdminAuditLogs.Add(new AdminAuditLog("system", "system", PersonNameBidiCleanup.LegacyV2MarkerAction,
                PersonNameBidiCleanup.MarkerTarget, string.Empty, "0 rows changed", "system"));
            db.ContactMessages.Add(new ContactMessage($"Visitor{lrm}Name", "", "visitor@example.test", "Hi", "A question about courses"));
            await db.SaveChangesAsync();
        }

        var cleanup = Cleanup(database.NewContext);
        Assert.Equal(1, await cleanup.RunAsync(default));

        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage($"Late{lrm}Visitor", "", "late@example.test", "Hi", "Another question"));
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await cleanup.RunAsync(default));

        await using var check = database.NewContext();
        Assert.Equal(1, await check.AdminAuditLogs.CountAsync(l =>
            l.TargetEntity == PersonNameBidiCleanup.MarkerTarget && l.ActionName == PersonNameBidiCleanup.MarkerAction));
        Assert.Contains($"Late{lrm}Visitor", await check.ContactMessages.Select(m => m.FullName).ToListAsync());
    }

    [Fact]
    public async Task MarkerForTheCurrentCharacterSet_LeavesStoredNamesAlone()
    {
        var lrm = ((char)0x200E).ToString();
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.AdminAuditLogs.Add(new AdminAuditLog("system", "system", PersonNameBidiCleanup.MarkerAction,
                PersonNameBidiCleanup.MarkerTarget, string.Empty, "0 rows changed", "system"));
            db.ContactMessages.Add(new ContactMessage($"Visitor{lrm}Name", "", "visitor@example.test", "Hi", "A question about courses"));
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await Cleanup(database.NewContext).RunAsync(default));

        await using var check = database.NewContext();
        Assert.Equal($"Visitor{lrm}Name", (await check.ContactMessages.AsNoTracking().SingleAsync()).FullName);
    }

    [Fact]
    public void TheMarkerCarriesTheVersionOfTheRefusedCharacterSet()
    {
        Assert.Matches("^[0-9a-f]{8}$", Madarik.Application.Common.Validators.ContentRules.BidiControlSetVersion);
        Assert.EndsWith(Madarik.Application.Common.Validators.ContentRules.BidiControlSetVersion, PersonNameBidiCleanup.MarkerAction, StringComparison.Ordinal);
    }

    /// <summary>The guard's binary comparison reaches SQL Server as a binary collation, not the column's default.</summary>
    [Fact]
    public void TheNameGuard_ComparesInBinary_OnSqlServer()
    {
        using var provider = new ServiceCollection().AddDataProtection().Services
            .AddDbContext<AppDbContext>(o => o.UseSqlServer("Server=unused;Database=unused"))
            .BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var binary = PersonNameBidiCleanup.BinaryCollation(db.Database.ProviderName);
        Assert.NotNull(binary);

        var sql = db.Users.Where(x => x.Id == "u1" && EF.Functions.Collate(x.FullNameEn, binary) == "Sara").ToQueryString();

        Assert.Contains("COLLATE Latin1_General_100_BIN2", sql, StringComparison.Ordinal);
    }

    /// <summary>No binary collation is known for another provider, so the job leaves every name alone rather than guess one.</summary>
    [Fact]
    public async Task OnAProviderWithoutAKnownBinaryCollation_TheCleanupDoesNotRun()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("bidi-" + Guid.NewGuid().ToString("N")).Options;
        await using (var db = new AppDbContext(options))
        {
            db.ContactMessages.Add(new ContactMessage($"Visitor{Rlo}Name", "", "visitor@example.test", "Hi", "A question about courses"));
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await Cleanup(() => new AppDbContext(options)).RunAsync(default));

        await using var check = new AppDbContext(options);
        Assert.Equal($"Visitor{Rlo}Name", (await check.ContactMessages.SingleAsync()).FullName);
        Assert.False(await MarkerWrittenAsync(check));
    }

    [Fact]
    public async Task TheNameCleanup_ClearsThePublicCache_WhenItChangedRows()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage($"Visitor{Rlo}Name", "", "visitor@example.test", "Hi", "A question about courses"));
            await db.SaveChangesAsync();
        }
        await using var clean = await SqliteTestDatabase.CreateAsync();

        // Clearing fails (Redis down): the cleanup is committed all the same and does not throw.
        var invalidator = new FailingInvalidator();
        Assert.Equal(0, await Cleanup(clean.NewContext, invalidator).RunAsync(default));
        Assert.Equal(0, invalidator.Calls);

        Assert.Equal(1, await Cleanup(database.NewContext, invalidator).RunAsync(default));
        Assert.Equal(1, invalidator.Calls);
        await using var check = database.NewContext();
        Assert.True(await MarkerWrittenAsync(check));
    }

    private sealed class FailingInvalidator : IPublicCacheInvalidator
    {
        public int Calls { get; private set; }

        public Task InvalidatePublicAsync(CancellationToken ct = default)
        {
            Calls++;
            throw new InvalidOperationException("The cache store is down.");
        }
    }
}
