using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Instructors.Commands.ApproveApplication;
using Madarik.Application.Features.Instructors.Commands.RejectApplication;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// A teaching application is decided once, each account has one instructor profile, and a failure to grant the role does not leave the application accepted without the role.
/// </summary>
public sealed class InstructorApplicationLifecycleTests
{
    private static readonly IOptions<AppOptions> Site = Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.example" });

    private static async Task<Guid> SeedApplicationAsync(SqliteTestDatabase database, bool withProfile = false)
    {
        await using var db = database.NewContext();
        db.Users.Add(new ApplicationUser { Id = "applicant-id", UserName = "a@academy.test", Email = "a@academy.test" });
        var application = new InstructorApplication("applicant-id", "Sara", "سارة", "Engineer", "مهندسة", "Ten years of backend work.", "عشر سنوات في الخوادم.");
        db.Add(application);
        if (withProfile)
            db.Add(new InstructorProfile("Sara", "سارة", "T", "ل", "B", "ن", "B", "ن", null, "applicant-id"));
        await db.SaveChangesAsync();
        return application.Id;
    }

    private static ApproveInstructorApplicationCommandHandler Approver(SqliteTestDatabase database, FakeRoles roles, out AppDbContext db)
    {
        db = database.NewContext();
        return new ApproveInstructorApplicationCommandHandler(db, TestUser.Admin(), roles, BlankUserDirectory.Instance, Site, database.Clock, new CountingNotifications());
    }

    private static RejectInstructorApplicationCommandHandler Rejecter(AppDbContext db, SqliteTestDatabase database)
        => new(db, TestUser.Admin(), BlankUserDirectory.Instance, Site, database.Clock, new CountingNotifications());

    [Fact]
    public async Task AnApprovedApplication_CannotBeRejectedLater()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = await SeedApplicationAsync(database);
        var approver = Approver(database, new FakeRoles(), out var db);
        await using (db)
            await approver.Handle(new(id), default);

        await using var context = database.NewContext();
        await Assert.ThrowsAsync<BusinessRuleException>(() => Rejecter(context, database).Handle(new(id, "Changed my mind about it."), default).AsTask());

        await using var check = database.NewContext();
        Assert.Equal(InstructorApplicationStatus.Approved, (await check.InstructorApplications.SingleAsync()).Status);
    }

    [Fact]
    public async Task ARejectedApplication_CannotBeApproved_TheApplicantAppliesAgain()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = await SeedApplicationAsync(database);
        await using (var db = database.NewContext())
            await Rejecter(db, database).Handle(new(id, "Add a link to your work."), default);

        var approver = Approver(database, new FakeRoles(), out var context);
        await using (context)
            await Assert.ThrowsAsync<BusinessRuleException>(() => approver.Handle(new(id), default).AsTask());
    }

    /// <summary>
    /// SEC-07: until the mailbox's owner confirms the address, the application may be a squatter's (their name, title and
    /// bio): approval is refused and creates no profile and no role.
    /// </summary>
    [Fact]
    public async Task AnApplicationFromAnUnconfirmedAccount_CannotBeApproved()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = await SeedApplicationAsync(database);

        var roles = new FakeRoles(emailConfirmed: false);
        var approver = Approver(database, roles, out var context);
        await using (context)
            await Assert.ThrowsAsync<BusinessRuleException>(() => approver.Handle(new(id), default).AsTask());

        await using var check = database.NewContext();
        Assert.Equal(InstructorApplicationStatus.Pending, (await check.InstructorApplications.SingleAsync()).Status);
        Assert.Empty(await check.InstructorProfiles.ToListAsync());
        Assert.Equal(0, roles.Promotions);
    }

    [Fact]
    public async Task Approving_ReusesTheProfileTheAccountAlreadyHas()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = await SeedApplicationAsync(database, withProfile: true);

        var roles = new FakeRoles();
        var approver = Approver(database, roles, out var context);
        Guid profileId;
        await using (context)
            profileId = await approver.Handle(new(id), default);

        await using var check = database.NewContext();
        var profile = Assert.Single(await check.InstructorProfiles.ToListAsync());
        Assert.Equal(profile.Id, profileId);
        Assert.Equal(1, roles.Promotions);
    }

    [Fact]
    public async Task ARefusedRoleGrant_LeavesTheApplicationPending()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = await SeedApplicationAsync(database);

        // The role is granted after the application and the profile are saved: the transaction must undo both.
        var approver = Approver(database, new FakeRoles(refusePromotion: true), out var context);
        await using (context)
            await Assert.ThrowsAsync<IdentityChangeRefusedException>(() => approver.Handle(new(id), default).AsTask());

        await using var check = database.NewContext();
        Assert.Equal(InstructorApplicationStatus.Pending, (await check.InstructorApplications.SingleAsync()).Status);
        Assert.Empty(await check.InstructorProfiles.ToListAsync());
    }

    [Fact]
    public async Task TheDatabase_RefusesASecondLiveProfileForOneAccount()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedApplicationAsync(database, withProfile: true);

        await using var db = database.NewContext();
        db.Add(new InstructorProfile("Sara", "سارة", "T", "ل", "B", "ن", "B", "ن", null, "applicant-id"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
