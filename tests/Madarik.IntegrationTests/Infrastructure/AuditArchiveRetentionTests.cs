using Madarik.Infrastructure.BackgroundJobs;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Privacy: audit logs stay 180 days in the database, then live one more year in an encrypted archive file. Housekeeping
/// deletes archive files older than Storage:AuditArchiveRetentionDays (default 365) and nothing else in the folder.
/// </summary>
public sealed class AuditArchiveRetentionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"audit-archives-{Guid.NewGuid():N}");

    public AuditArchiveRetentionTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Archive(string name, DateTime writtenUtc)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    [Fact]
    public void ArchivesOlderThanTheRetention_AreDeleted_YoungerOnesAndOtherFilesStay()
    {
        var now = TestClock.NowUtc;
        var expired = Archive("audit-archive-20250101-AAAAAAAAAAAAAAAA.json.protected", now.AddDays(-366));
        var lastDay = Archive("audit-archive-20250102-BBBBBBBBBBBBBBBB.json.protected", now.AddDays(-365));
        var recent = Archive("audit-archive-20260101-CCCCCCCCCCCCCCCC.json.protected", now.AddDays(-10));
        var unrelated = Archive("notes.txt", now.AddDays(-1000));

        var deleted = DatabaseHousekeepingBackgroundService.PruneAuditArchives(_folder, now, 365);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(expired));
        Assert.True(File.Exists(lastDay));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void AMissingFolder_DeletesNothing()
        => Assert.Equal(0, DatabaseHousekeepingBackgroundService.PruneAuditArchives(Path.Combine(_folder, "absent"), TestClock.NowUtc, 365));

    [Theory]
    [InlineData(null, 365)]
    [InlineData("30", 30)]
    [InlineData("0", 1)]
    public void Retention_IsConfigurable_DefaultsToAYear_AndIsAtLeastOneDay(string? configured, int expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configured is null ? [] : [new("Storage:AuditArchiveRetentionDays", configured)])
            .Build();

        Assert.Equal(expected, DatabaseHousekeepingBackgroundService.AuditArchiveRetentionDays(configuration));
    }
}
