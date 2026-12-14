using Madarik.Application.Features.Instructors.Profile;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static Madarik.IntegrationTests.Handlers.InstructorProfileChangeScenario;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Two saves of the same "My profile" form at once (a double click) end as one profile and one pending request.</summary>
public sealed class ParallelProfileSavesLeaveOnePendingRequestTests
{
    private sealed class RunsFirst(Func<Task> competing) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await competing();
            }
            return result;
        }
    }

    /// <summary>Two first saves at once (a double click): the unique indexes keep one, the other is refused like a stale form.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParallelFirstSaves_LeaveOnePendingRequest(bool hasProfile)
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        var userId = hasProfile ? OwnerId : OtherId;
        var form = await OpenFormAsync(database, userId);

        await using (var db = database.NewContext(new RunsFirst(async () =>
        {
            await using var competing = database.NewContext();
            await new SaveMyInstructorProfileCommandHandler(competing, TestUser.Instructor(userId), database.Clock)
                .Handle(Save(Proposed with { TitleEn = "First click" }, form), default);
        })))
        {
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
                await new SaveMyInstructorProfileCommandHandler(db, TestUser.Instructor(userId), database.Clock)
                    .Handle(Save(Proposed with { TitleEn = "Second click" }, form), default));
        }

        await using var check = database.NewContext();
        var pending = await check.InstructorProfileChangeRequests.AsNoTracking()
            .Where(r => r.Status == ProfileChangeStatus.Pending && r.InstructorProfile!.ApplicationUserId == userId).ToListAsync();
        Assert.Equal("First click", Assert.Single(pending).TitleEn);
        Assert.Single(await check.InstructorProfiles.AsNoTracking().Where(p => p.ApplicationUserId == userId).ToListAsync());
    }
}
