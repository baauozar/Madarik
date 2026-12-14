using Madarik.Domain.Entities;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>AuditAndOutboxInterceptor: deletes become soft deletes, and audit fields are written.</summary>
public sealed class InterceptorTests
{
    [Fact]
    public async Task Delete_BecomesSoftDelete_AndIsHiddenByTheQueryFilter()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();

        Guid id;
        await using (var db = database.NewContext())
        {
            var category = new Category("Engineering", "الهندسة", "engineering");
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            id = category.Id;

            db.Categories.Remove(category);
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            Assert.False(await db.Categories.AnyAsync(c => c.Id == id));
            var raw = await db.Categories.IgnoreQueryFilters().SingleAsync(c => c.Id == id);
            Assert.True(raw.IsDeleted);
        }
    }

    [Fact]
    public async Task Insert_StampsCreatedAtFromTheClock()
    {
        var at = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await using var database = await SqliteTestDatabase.CreateAsync(new FakeTimeProvider(at));
        await using var db = database.NewContext();

        var category = new Category("Data", "البيانات", "data");
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        Assert.Equal(at.UtcDateTime, category.CreatedAtUtc);
    }

    [Fact]
    public async Task NewOutboxMessage_IsScheduledWithTheClock()
    {
        // The message used to be scheduled with DateTime.UtcNow while the processor compared against TimeProvider.
        var at = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await using var database = await SqliteTestDatabase.CreateAsync(new FakeTimeProvider(at));
        await using var db = database.NewContext();

        var message = new OutboxMessage("Test", "{}");
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync();

        Assert.Equal(at.UtcDateTime, message.OccurredOnUtc);
        Assert.Equal(at.UtcDateTime, message.NextAttemptAtUtc);

        message.RecordFailure("smtp down", at.UtcDateTime);
        Assert.Equal(at.UtcDateTime.AddSeconds(10), message.NextAttemptAtUtc);
    }

    [Fact]
    public async Task EventTimesThatEqualCreation_ComeFromTheClock()
    {
        var at = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await using var database = await SqliteTestDatabase.CreateAsync(new FakeTimeProvider(at));
        await using var db = database.NewContext();

        var log = new AdminAuditLog("admin", "a@test", "Action", "Entity", "1", "details");
        db.AdminAuditLogs.Add(log);
        await db.SaveChangesAsync();

        Assert.Equal(at.UtcDateTime, log.OccurredAtUtc);
    }

    /// <summary>The domain and the handlers never read the machine clock: time comes from the injected TimeProvider.</summary>
    [Fact]
    public void SourceCode_NeverReadsTheMachineClockDirectly()
    {
        var dir = RepoPaths.Root;
        var pattern = new System.Text.RegularExpressions.Regex(@"\bDateTime(Offset)?\.(UtcNow|Now)\b");
        var offenders = Directory.EnumerateFiles(Path.Combine(dir!, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => pattern.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(dir!, f))
            .ToList();

        Assert.Empty(offenders);
    }
}
