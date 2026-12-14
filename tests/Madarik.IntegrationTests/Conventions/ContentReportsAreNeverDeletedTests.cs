using System.Text.RegularExpressions;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The unique index on a report's (Target, TargetId, ReporterUserId) has no soft-delete filter because no path deletes a
/// report: account erasure rewrites the reporter to a per-user tombstone and keeps the row. A new delete path would let a
/// soft-deleted row block the same person's next report, so it fails here until the index gets a `[IsDeleted] = 0` filter.
/// The source scan is a best-effort guard: a chain split over several lines or an alias of the set can slip past it. The
/// model check is the second guard and pins the pairing that makes a delete dangerous: the global `!IsDeleted` filter hides a
/// soft-deleted row while the unique index (no filter) still counts it, so the pair is asserted as it stands.
/// </summary>
public sealed partial class ContentReportsAreNeverDeletedTests
{
    [GeneratedRegex(@"ContentReports\b.*\.(Remove|RemoveRange|ExecuteDelete|ExecuteDeleteAsync)\s*\(")]
    private static partial Regex DeletingTheSet();

    [Fact]
    public void NoSourceFileRemovesReports()
    {
        string[] skipped = ["bin", "obj", "Migrations", "node_modules", "wwwroot"];
        var offenders = Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(skipped.Contains))
            .Where(f => File.ReadAllLines(Path.Join(RepoPaths.Root, f))
                .Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && DeletingTheSet().IsMatch(line)))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void AReport_IsNotHardDeletable()
    {
        Assert.False(typeof(IHardDeletable).IsAssignableFrom(typeof(ContentReport)));
    }

    [Fact]
    public void TheModel_KeepsTheUnfilteredUniqueIndexOnlyWhileNothingCanDeleteAReport()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ReportsModel_{Guid.NewGuid():N}").Options);
        var type = db.Model.FindEntityType(typeof(ContentReport))!;
        var unique = type.GetIndexes().Single(i => i.IsUnique
            && i.Properties.Select(p => p.Name).SequenceEqual([nameof(ContentReport.Target), nameof(ContentReport.TargetId), nameof(ContentReport.ReporterUserId)]));

        // If the index ever gets a soft-delete filter, a delete path becomes safe: revise this test and the scan together.
        Assert.Null(unique.GetFilter());
        Assert.NotEmpty(type.GetDeclaredQueryFilters());
    }

    [Fact]
    public void TheScan_SeesARemoval()
    {
        Assert.Matches(DeletingTheSet(), "dbContext.ContentReports.RemoveRange(rows);");
        Assert.Matches(DeletingTheSet(), "await dbContext.ContentReports.Where(r => r.Id == id).ExecuteDeleteAsync(ct);");
    }
}
