using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Madarik.IntegrationTests.Handlers.InstructorProfileChangeScenario;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Housekeeping keeps a profile change request for 180 days after its decision or withdrawal; a pending one stays.</summary>
public sealed class DecidedProfileChangesArePurgedTests
{
    [Fact]
    public async Task DeletesDecidedAndWithdrawnRequests180DaysLater_NeverAPendingOne()
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        var now = TestClock.NowUtc;
        await using (var db = database.NewContext())
        {
            var approved = new InstructorProfileChangeRequest(profileId, Proposed, now);
            approved.Approve("admin-id", now);
            var rejectedLater = new InstructorProfileChangeRequest(profileId, Proposed, now);
            rejectedLater.Reject("admin-id", "Not this time.", now.AddDays(200));
            var withdrawn = new InstructorProfileChangeRequest(profileId, Proposed, now);
            db.AddRange(approved, rejectedLater, withdrawn);
            await db.SaveChangesAsync();
            db.InstructorProfileChangeRequests.Remove(withdrawn);   // soft delete, stamped at "now" by the interceptor
            await db.SaveChangesAsync();
            db.InstructorProfileChangeRequests.Add(new InstructorProfileChangeRequest(profileId, Proposed, now.AddDays(-400)));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            Assert.Equal(2, await DatabaseHousekeepingBackgroundService.PurgeDecidedProfileChangesAsync(db, now.AddDays(1), default));

        await using var check = database.NewContext();
        var left = await check.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking().Select(r => r.Status).ToListAsync();
        Assert.Equal(new[] { ProfileChangeStatus.Pending, ProfileChangeStatus.Rejected }, left.Order().ToArray());
        Assert.Equal(TimeSpan.FromDays(180), DatabaseHousekeepingBackgroundService.ProfileChangeRetention);
    }
}
