using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Madarik.IntegrationTests.Handlers.InstructorProfileChangeScenario;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Deleting an instructor account deletes its profile change requests before the profile (the key is Restrict).</summary>
public sealed class DeletingAnInstructorAccountRemovesItsProfileChangesTests
{
    [Fact]
    public async Task DeletingTheAccount_DeletesItsRequestsBeforeItsProfile()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        await using (var db = database.NewContext())
            await Rejecter(db, database.Clock).Handle(new RejectInstructorProfileChangeCommand(review.RequestId, "Not this time.", review.RequestRowVersion), default);
        await SaveAsync(database, OwnerId, Proposed with { TitleEn = "Again" });
        await SaveAsync(database, OtherId, Proposed);   // another account's request stays

        // The profile key is Restrict: deleting the profile before its requests would fail here (SQLite enforces it).
        await using (var db = database.NewContext())
        {
            var result = await new DeleteUserAccountCommandHandler(new FakeAccounts(), db, TestUser.Admin(),
                TestSessions.Tracker(database.Clock), new NoLiveSessions(), new RecordingAudit(), database.Clock)
                .Handle(new DeleteUserAccountCommand(OwnerId), default);
            Assert.Equal(UserAccountOutcome.Done, result.Outcome);
        }

        await using var check = database.NewContext();
        Assert.Empty(await check.InstructorProfiles.IgnoreQueryFilters().AsNoTracking().Where(p => p.ApplicationUserId == OwnerId).ToListAsync());
        var left = await check.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking().Include(r => r.InstructorProfile).ToListAsync();
        Assert.Equal(OtherId, Assert.Single(left).InstructorProfile!.ApplicationUserId);
    }
}
