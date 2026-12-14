using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The admin users page was one unbounded table (every account, with up to seven forms per row).
/// It is paged and searchable now, while the header counts and the last-admin rule still see every account.
/// </summary>
public sealed class AdminUsersPageTests
{
    private static async Task<SqliteTestDatabase> SeedAsync(int students)
    {
        var database = await SqliteTestDatabase.CreateAsync();
        await using var db = database.NewContext();
        var adminRole = new IdentityRole(AppRoles.Admin) { NormalizedName = AppRoles.Admin.ToUpperInvariant() };
        db.Roles.Add(adminRole);
        db.Users.Add(new ApplicationUser { Id = "admin", UserName = "boss@academy.test", Email = "boss@academy.test", FullNameEn = "Boss" });
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = "admin", RoleId = adminRole.Id });
        for (var i = 0; i < students; i++)
            db.Users.Add(new ApplicationUser
            {
                Id = $"s{i:D3}",
                UserName = $"student{i}@academy.test",
                Email = $"student{i}@academy.test",
                FullNameEn = $"Student {i}",
                LockoutEnd = i == 0 ? TestClock.Start.AddDays(1) : null,
            });
        await db.SaveChangesAsync();
        return database;
    }

    private static GetAdminUsersQueryHandler Handler(SqliteTestDatabase database)
        => new(new IdentityAccountAdminService(null!, database.NewContext(), TestClock.New(), new TwoFactorStatusCache(TestClock.New())));

    [Fact]
    public async Task ThePage_IsBounded_AndTheCountsCoverEveryAccount()
    {
        await using var database = await SeedAsync(students: 30);

        var page = await Handler(database).Handle(new GetAdminUsersQuery(Page: 2, PageSize: 25), default);

        Assert.Equal(6, page.Items.Count);          // 31 accounts, 25 per page
        Assert.Equal(2, page.CurrentPage);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(31, page.TotalAccounts);
        Assert.Equal(1, page.LockedAccounts);
        Assert.Equal(1, page.AdminAccounts);         // even when the admin is not on this page
    }

    [Fact]
    public async Task Search_MatchesEmailOrName()
    {
        await using var database = await SeedAsync(students: 30);

        var byEmail = await Handler(database).Handle(new GetAdminUsersQuery("boss@"), default);
        var byName = await Handler(database).Handle(new GetAdminUsersQuery("Student 1"), default);

        Assert.Equal("admin", Assert.Single(byEmail.Items).Id);
        Assert.Contains(AppRoles.Admin, byEmail.Items[0].Roles);
        Assert.Equal(11, byName.MatchingAccounts);  // Student 1 and Student 10..19
        Assert.Equal(31, byName.TotalAccounts);
    }

    [Fact]
    public async Task OnlyAStaffAccountWithout2FA_IsFlaggedForAWarning()
    {
        await using var database = await SeedAsync(students: 2);
        await using (var db = database.NewContext())
        {
            var instructorRole = new IdentityRole(AppRoles.Instructor) { NormalizedName = AppRoles.Instructor.ToUpperInvariant() };
            db.Roles.Add(instructorRole);
            db.Users.AddRange(
                new ApplicationUser { Id = "teacher", UserName = "t@academy.test", Email = "t@academy.test", FullNameEn = "Teacher" },
                new ApplicationUser { Id = "teacher2fa", UserName = "t2@academy.test", Email = "t2@academy.test", FullNameEn = "Teacher Safe", TwoFactorEnabled = true });
            db.UserRoles.AddRange(
                new IdentityUserRole<string> { UserId = "teacher", RoleId = instructorRole.Id },
                new IdentityUserRole<string> { UserId = "teacher2fa", RoleId = instructorRole.Id });
            await db.SaveChangesAsync();
        }

        var rows = (await Handler(database).Handle(new GetAdminUsersQuery(PageSize: 25), default)).Items.ToDictionary(u => u.Id);

        Assert.True(rows["admin"].IsStaffWithoutTwoFactor);       // admin, 2FA off
        Assert.True(rows["teacher"].IsStaffWithoutTwoFactor);     // instructor, 2FA off
        Assert.False(rows["teacher2fa"].IsStaffWithoutTwoFactor); // instructor, 2FA on
        Assert.False(rows["s000"].IsStaffWithoutTwoFactor);       // student, 2FA off: neutral
    }
}
