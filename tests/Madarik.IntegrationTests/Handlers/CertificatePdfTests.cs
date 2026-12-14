using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Courses;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Certificates;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Generating a PDF certificate, storing it on disk (atomic write, delete on revoke, periodic cleanup), and the generation limit.</summary>
public sealed class CertificatePdfTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "madarik-cert-" + Guid.NewGuid().ToString("N"));

    public CertificatePdfTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class TempHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Madarik.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private string CacheDir => Path.Combine(_root, "App_Data", "certificates");

    private QuestPdfCertificateGenerator NewGenerator() => new(new TempHostEnvironment(_root), TestClock.New());

    private static Task<bool> StillValid(CancellationToken ct) => Task.FromResult(true);

    private static CertificateVerificationDto Certificate(string code, string nameEn = "Sara Ali", string nameAr = "سارة علي") => new(
        true, code, nameEn, nameAr, "Clean Architecture", "المعمارية النظيفة",
        new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), $"https://madarik.example/verify/{code}");

    [Fact]
    public async Task GeneratesAPdfForAVerifiedCertificate()
    {
        var pdf = await NewGenerator().GetOrGenerateCertificatePdfAsync(Certificate("ABCD1234EFGH5678"), StillValid);

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));

        // Same fonts as the site: Latin in Geist, Arabic in Readex Pro (both embedded, never a system fallback).
        var raw = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.Contains("Geist", raw);
        Assert.Contains("ReadexPro", raw);
        Assert.True(File.Exists(Path.Combine(CacheDir, $"ABCD1234EFGH5678.{QuestPdfCertificateGenerator.LayoutVersion}.pdf")));
    }

    [Fact]
    public void TheSheetCarriesFaintNotebookRules_EveryRuleGap()
    {
        var svg = QuestPdfCertificateGenerator.RuledLinesSvg(new QuestPDF.Infrastructure.Size(700, 100));

        Assert.Equal(4, System.Text.RegularExpressions.Regex.Count(svg, "<line "));   // 24, 48, 72, 96
        Assert.Contains("y1=\"24\"", svg);
        Assert.Contains("stroke-opacity=\".16\"", svg);
    }

    [Fact]
    public async Task CertificateGenerator_IsASingleton_SoTheThrottleCounts()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused" })
            .Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IHostEnvironment>(new TempHostEnvironment(_root));
        services.AddSingleton<TimeProvider>(TestClock.New());
        services.AddInfrastructureServices(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });

        ICertificatePdfGenerator InNewScope()
        {
            using var scope = provider.CreateScope();
            return scope.ServiceProvider.GetRequiredService<ICertificatePdfGenerator>();
        }

        var first = InNewScope();
        Assert.Same(first, InNewScope());
        Assert.Same(first, provider.GetRequiredService<QuestPdfCertificateGenerator>());   // the sweep uses the same files and counter

        // Each request used to get its own counter: 30 generations through different scopes use up the one cap.
        for (var i = 0; i < 30; i++)
            ((QuestPdfCertificateGenerator)InNewScope()).EnforceGenerationRateCap($"learner-{i}");

        await Assert.ThrowsAsync<BusinessRuleException>(() => InNewScope().GetOrGenerateCertificatePdfAsync(Certificate("CODE30"), StillValid));
    }

    [Fact]
    public async Task CachedPdf_IsServedWithoutCountingTowardTheCap()
    {
        var generator = NewGenerator();
        var cached = Path.Combine(CacheDir, $"CACHED.{QuestPdfCertificateGenerator.LayoutVersion}.pdf");
        await File.WriteAllBytesAsync(cached, [7]);
        for (var i = 0; i < 30; i++)
            generator.EnforceGenerationRateCap($"learner-{i}");

        // The cap counts real generations only: a file already on disk is still served when the cap is used up.
        Assert.Equal([7], await generator.GetOrGenerateCertificatePdfAsync(Certificate("cached"), StillValid));
        await Assert.ThrowsAsync<BusinessRuleException>(() => generator.GetOrGenerateCertificatePdfAsync(Certificate("NEWCODE"), StillValid));
    }

    /// <summary>
    /// Visitors (no account) share only part of the server's budget, and one account only a few generations, so a handful
    /// of networks holding fresh codes cannot block every learner's first download for a minute at a time.
    /// </summary>
    [Fact]
    public void VisitorsUseOnlyTheirShare_SoLearnersCanStillDownload()
    {
        var generator = NewGenerator();
        for (var i = 0; i < QuestPdfCertificateGenerator.MaxVisitorGenerationsPerMinute; i++)
            generator.EnforceGenerationRateCap();

        Assert.Throws<BusinessRuleException>(() => generator.EnforceGenerationRateCap());   // the visitors' share is used up
        generator.EnforceGenerationRateCap("learner-a");                                    // a learner still gets theirs

        for (var i = 1; i < QuestPdfCertificateGenerator.MaxGenerationsPerAccountPerMinute; i++)
            generator.EnforceGenerationRateCap("learner-a");
        Assert.Throws<BusinessRuleException>(() => generator.EnforceGenerationRateCap("learner-a"));   // one account's own limit
        generator.EnforceGenerationRateCap("learner-b");
    }

    /// <summary>
    /// F20: the account share was shared by every account, so a few throwaway sign-ups plus a few networks holding fresh
    /// codes still used up the whole budget. A learner downloading their own certificate is outside that shared budget.
    /// </summary>
    [Fact]
    public void ALearnersOwnCertificate_IsServed_EvenWhenStrangersUsedTheWholeBudget()
    {
        var generator = NewGenerator();
        for (var i = 0; i < QuestPdfCertificateGenerator.MaxVisitorGenerationsPerMinute; i++)
            generator.EnforceGenerationRateCap();
        for (var account = 0; ; account++)
        {
            try
            {
                generator.EnforceGenerationRateCap($"throwaway-{account}");
            }
            catch (BusinessRuleException)
            {
                break;   // the shared budget is used up
            }
        }
        Assert.Throws<BusinessRuleException>(() => generator.EnforceGenerationRateCap("another-stranger"));

        generator.EnforceGenerationRateCap("owner", ownsCertificate: true);

        // The owner's own few a minute still apply.
        for (var i = 1; i < QuestPdfCertificateGenerator.MaxGenerationsPerAccountPerMinute; i++)
            generator.EnforceGenerationRateCap("owner", ownsCertificate: true);
        Assert.Throws<BusinessRuleException>(() => generator.EnforceGenerationRateCap("owner", ownsCertificate: true));
    }

    [Fact]
    public async Task OnlyTheCertificatesOwner_SkipsTheSharedBudget()
    {
        var generator = NewGenerator();
        for (var i = 0; i < QuestPdfCertificateGenerator.MaxVisitorGenerationsPerMinute; i++)
            generator.EnforceGenerationRateCap();
        for (var account = 0; account < 2; account++)
            for (var i = 0; i < QuestPdfCertificateGenerator.MaxGenerationsPerAccountPerMinute; i++)
                generator.EnforceGenerationRateCap($"throwaway-{account}");

        var owned = Certificate("OWNED") with { OwnerUserId = "owner" };
        await Assert.ThrowsAsync<BusinessRuleException>(
            () => generator.GetOrGenerateCertificatePdfAsync(owned, _ => Task.FromResult(true), signedInUserId: "not-the-owner"));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(
            await generator.GetOrGenerateCertificatePdfAsync(owned, _ => Task.FromResult(true), signedInUserId: "owner"), 0, 4));
    }

    [Fact]
    public async Task CertificateRevokedDuringGeneration_LeavesNoPdfOnDisk()
    {
        var generator = NewGenerator();

        // The refund committed (and found no file to remove) while this PDF was being rendered.
        var pdf = await generator.GetOrGenerateCertificatePdfAsync(Certificate("REFUNDED"), _ => Task.FromResult(false));

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));   // the request that verified it gets its copy
        Assert.Empty(Directory.GetFiles(CacheDir));                              // nothing with the student's name stays behind
    }

    /// <summary>A v5 file may still print a name holding bidi controls (SEC-04): it is never served again, and the sweep deletes it.</summary>
    [Fact]
    public async Task ACertificatePdfCachedBeforeTheNameCleanup_IsDrawnAgainWithTheCleanName()
    {
        var generator = NewGenerator();
        // Warm up: the first PDF loads QuestPDF and the fonts.
        await generator.GetOrGenerateCertificatePdfAsync(Certificate("WARMUP"), StillValid);
        var drawnBeforeTheCleanup = Path.Combine(CacheDir, "CLEANED.v5.pdf");
        await File.WriteAllBytesAsync(drawnBeforeTheCleanup, [7]);

        var pdf = await generator.GetOrGenerateCertificatePdfAsync(Certificate("CLEANED", "SaraAli", "سارةعلي"), StillValid);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.True(File.Exists(Path.Combine(CacheDir, $"CLEANED.{QuestPdfCertificateGenerator.LayoutVersion}.pdf")));
        Assert.Contains("CLEANED", generator.PruneOldLayoutsAndListCodes());
        Assert.False(File.Exists(drawnBeforeTheCleanup));
    }

    [Fact]
    public async Task InterruptedWrite_LeavesNoPartialPdf()
    {
        Directory.CreateDirectory(CacheDir);
        var finalPath = Path.Combine(CacheDir, "ABC.v5.pdf");

        await Assert.ThrowsAsync<IOException>(() => QuestPdfCertificateGenerator.WriteAtomicallyAsync(finalPath, async (stream, ct) =>
        {
            await stream.WriteAsync(new byte[512], ct);
            throw new IOException("Disk full");
        }, default));

        Assert.False(File.Exists(finalPath));
        Assert.Empty(Directory.GetFiles(CacheDir));   // no temp file left behind either

        // An existing complete file is replaced only by another complete one.
        await File.WriteAllBytesAsync(finalPath, [1, 2, 3]);
        await Assert.ThrowsAsync<IOException>(() => QuestPdfCertificateGenerator.WriteAtomicallyAsync(finalPath, async (stream, ct) =>
        {
            await stream.WriteAsync(new byte[512], ct);
            throw new IOException("Disk full");
        }, default));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(finalPath));

        await QuestPdfCertificateGenerator.WriteAtomicallyAsync(finalPath, (stream, ct) => stream.WriteAsync(new byte[] { 9 }, ct).AsTask(), default);
        Assert.Equal([9], await File.ReadAllBytesAsync(finalPath));
        Assert.Single(Directory.GetFiles(CacheDir));
    }

    [Fact]
    public void RemoveCachedPdf_DeletesEveryLayoutOfThatCodeOnly()
    {
        var generator = NewGenerator();
        File.WriteAllBytes(Path.Combine(CacheDir, "ABC.v4.pdf"), [1]);
        File.WriteAllBytes(Path.Combine(CacheDir, "ABC.v5.pdf"), [1]);
        File.WriteAllBytes(Path.Combine(CacheDir, "ABCD.v5.pdf"), [1]);

        generator.RemoveCachedPdf("abc");

        Assert.Equal(["ABCD.v5.pdf"], Directory.GetFiles(CacheDir).Select(Path.GetFileName));
    }

    /// <summary>The file name and the IOException message (the full path) both carry the code, which names a person.</summary>
    [NotAsRootFact]
    public void APruneFailure_IsLoggedWithoutTheCertificateCode()
    {
        var logger = new RecordingLogger<QuestPdfCertificateGenerator>();
        var generator = new QuestPdfCertificateGenerator(new TempHostEnvironment(_root), TestClock.New(), logger);
        var file = Path.Combine(CacheDir, "SECRETCODE42.v4.pdf");   // an old layout: the cleanup pass deletes it
        File.WriteAllBytes(file, [1]);

        using (UndeletableFiles(file))
        {
            generator.PruneOldLayoutsAndListCodes();
            generator.RemoveCachedPdf("SECRETCODE42");
        }

        Assert.Equal(2, logger.Entries.Count);
        Assert.All(logger.Entries, e =>
        {
            Assert.Null(e.Exception);
            Assert.DoesNotContain("SECRETCODE42", e.Message, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>Windows refuses to delete a file open without sharing; elsewhere a folder without write permission refuses it.</summary>
    private IDisposable UndeletableFiles(string file)
        => OperatingSystem.IsWindows()
            ? new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)
            : new ReadOnlyFolder(CacheDir);

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private sealed class ReadOnlyFolder : IDisposable
    {
        private readonly string _path;
        private readonly UnixFileMode _mode;

        public ReadOnlyFolder(string path)
        {
            _path = path;
            _mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        public void Dispose() => File.SetUnixFileMode(_path, _mode);
    }

    [Fact]
    public async Task Sweep_DeletesOrphanPdfs()
    {
        var generator = NewGenerator();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Sweep_{Guid.NewGuid():N}").Options);
        var course = await SeedCourseAsync(db);
        var enrollment = new Enrollment("student-1", "Sara Ali", course.Id);
        enrollment.MarkCompleted(TestClock.NowUtc, "VALID");
        db.Add(enrollment);
        await db.SaveChangesAsync();

        var current = QuestPdfCertificateGenerator.LayoutVersion;
        File.WriteAllBytes(Path.Combine(CacheDir, $"VALID.{current}.pdf"), [1]);
        File.WriteAllBytes(Path.Combine(CacheDir, $"REVOKED.{current}.pdf"), [1]);   // refunded or erased on another server
        File.WriteAllBytes(Path.Combine(CacheDir, "VALID.v4.pdf"), [1]);              // old layout
        var staleTemp = Path.Combine(CacheDir, $"VALID.{current}.pdf.0001.tmp");
        var freshTemp = Path.Combine(CacheDir, $"VALID.{current}.pdf.0002.tmp");
        File.WriteAllBytes(staleTemp, [1]);
        File.WriteAllBytes(freshTemp, [1]);
        File.SetLastWriteTimeUtc(staleTemp, TestClock.NowUtc.AddHours(-2));
        File.SetLastWriteTimeUtc(freshTemp, TestClock.NowUtc);                         // may be a write in progress

        var removed = await DatabaseHousekeepingBackgroundService.SweepCertificatePdfsAsync(generator, db, default);

        Assert.Equal(1, removed);
        Assert.Equal(
            new[] { $"VALID.{current}.pdf", $"VALID.{current}.pdf.0002.tmp" }.Order(),
            Directory.GetFiles(CacheDir).Select(f => Path.GetFileName(f)!).Order());
    }

    [Fact]
    public async Task Certificate_ShowsBothNames()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Names_{Guid.NewGuid():N}").Options);
        var course = await SeedCourseAsync(db);
        var enrollment = new Enrollment("student-1", course.Id, "Sara Ali", "سارة علي");
        enrollment.MarkCompleted(TestClock.NowUtc, "BOTHNAMES");
        db.Add(enrollment);
        await db.SaveChangesAsync();

        var dto = await new VerifyCertificateQueryHandler(db, Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.example" }))
            .Handle(new VerifyCertificateQuery("bothnames"), default);

        Assert.True(dto.IsFound);
        Assert.Equal("Sara Ali", dto.StudentNameEn);
        Assert.Equal("سارة علي", dto.StudentNameAr);
        Assert.True(QuestPdfCertificateGenerator.ShowsSecondName(dto));
        Assert.False(QuestPdfCertificateGenerator.ShowsSecondName(dto with { StudentNameAr = "sara ali" }));   // one name typed twice: shown once

        var pdf = await NewGenerator().GetOrGenerateCertificatePdfAsync(dto, StillValid);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Theory]
    [InlineData(true, "Sara Ali", "سارة علي", "سارة علي", "Sara Ali")]     // Arabic page: Arabic name first
    [InlineData(false, "Sara Ali", "سارة علي", "Sara Ali", "سارة علي")]    // English page: English name first
    [InlineData(true, "Sara Ali", " sara ali ", "sara ali", null)]          // one name typed twice: shown once
    [InlineData(true, "Sara Ali", "", "Sara Ali", null)]                    // missing page-language name: the other one leads
    [InlineData(false, "", "سارة علي", "سارة علي", null)]
    public void VerifyPage_ShowsThePageLanguageNameFirst(bool isArabic, string nameEn, string nameAr, string primary, string? secondary)
    {
        var names = Madarik.WebUI.Formatting.CertificateNames.ForPage(Certificate("CODE", nameEn, nameAr), isArabic);

        Assert.Equal(primary, names.Primary);
        Assert.Equal(secondary, names.Secondary);
    }

    private static async Task<Course> SeedCourseAsync(AppDbContext db)
    {
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        return course;
    }
}
