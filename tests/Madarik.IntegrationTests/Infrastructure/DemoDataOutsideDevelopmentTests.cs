using System.Collections.Concurrent;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// A showcase on a live host starts with the demo catalogue only through the second opt-in
/// Seed:AllowDemoDataOutsideDevelopment, never a default password, never a demo staff login. The sites here run the
/// non-Development environment "Testing" through the real Program.cs seeding.
/// </summary>
public sealed class DemoDataOutsideDevelopmentTests
{
    private const string StudentEmail = "demo.student@madarik.example";
    private const string InstructorEmail = "demo.instructor@madarik.example";
    private const string Password = "Demo-Pass-9f3k-Q!";

    private sealed class Site(
        bool demoData, bool optIn, string? studentPassword, string? instructorPassword) : TestSite
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("Seed:DemoData", demoData ? "true" : "false");
            builder.UseSetting(IdentitySeeder.AllowDemoDataOutsideDevelopmentKey, optIn ? "true" : "false");
            builder.UseSetting("Seed:StudentEmail", StudentEmail);
            builder.UseSetting("Seed:StudentPassword", studentPassword);
            builder.UseSetting("Seed:InstructorEmail", InstructorEmail);
            builder.UseSetting("Seed:InstructorPassword", instructorPassword);
        }

        protected override void ConfigureServices(IServiceCollection services)
            => services.AddSingleton<ILogEventSink>(new Capture(Events));

        public async Task<(int Courses, int Users)> CountsAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return (await db.Courses.CountAsync(), await db.Users.CountAsync());
        }

        public async Task<ApplicationUser?> FindAsync(string email)
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        }

        public async Task<IList<string>> RolesOfAsync(ApplicationUser user)
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(user);
        }
    }

    private sealed class Capture(ConcurrentQueue<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Enqueue(logEvent);
    }

    [Fact]
    public async Task DemoDataTrue_WithoutTheSecondOptIn_SeedsNothingOutsideDevelopment()
    {
        await using var site = new Site(demoData: true, optIn: false, Password, Password);

        var (courses, _) = await site.CountsAsync();

        Assert.Equal(0, courses);
        Assert.Null(await site.FindAsync(StudentEmail));
    }

    [Fact]
    public async Task TheOptIn_WithoutDemoData_SeedsNothing()
    {
        await using var site = new Site(demoData: false, optIn: true, Password, Password);

        var (courses, _) = await site.CountsAsync();

        Assert.Equal(0, courses);
        Assert.Null(await site.FindAsync(StudentEmail));
    }

    [Fact]
    public async Task BothSwitches_SeedTheCatalogueAndADemoStudent_ButNoDemoInstructorLogin_AndWarn()
    {
        await using var site = new Site(demoData: true, optIn: true, Password, Password);

        var (courses, _) = await site.CountsAsync();

        Assert.True(courses > 0);
        var student = await site.FindAsync(StudentEmail);
        Assert.NotNull(student);
        Assert.Equal([AppRoles.Student], await site.RolesOfAsync(student));
        Assert.Null(await site.FindAsync(InstructorEmail));
        Assert.Contains(site.Events, e => e.Level == LogEventLevel.Warning &&
            e.MessageTemplate.Text.Contains("seeded outside Development", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutADemoStudentPassword_NoDemoAccountWithALoginIsCreated()
    {
        await using var site = new Site(demoData: true, optIn: true, studentPassword: null, instructorPassword: Password);

        var (courses, _) = await site.CountsAsync();

        Assert.True(courses > 0);
        Assert.Null(await site.FindAsync(StudentEmail));
        Assert.Null(await site.FindAsync(InstructorEmail));
        using var scope = site.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.DoesNotContain(await db.Users.ToListAsync(), u => !string.IsNullOrEmpty(u.PasswordHash));
    }

    [Fact]
    public async Task SeedingTwice_AddsNothingTheSecondTime()
    {
        await using var site = new Site(demoData: true, optIn: true, Password, Password);
        var first = await site.CountsAsync();

        await IdentitySeeder.SeedAllAsync(site.Services);

        Assert.Equal(first, await site.CountsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DemoStudent_ExistingForeignAccount_IsNotAdopted(bool unconfirmed)
    {
        await using var site = new Site(demoData: true, optIn: true, Password, Password);
        using (var scope = site.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(StudentEmail))!;
            if (unconfirmed)
            {
                user.EmailConfirmed = false;
                Assert.True((await users.UpdateAsync(user)).Succeeded);
            }
            else
            {
                Assert.True((await users.RemoveFromRoleAsync(user, AppRoles.Student)).Succeeded);
            }
        }

        await IdentitySeeder.SeedAllAsync(site.Services);

        var foreign = await site.FindAsync(StudentEmail);
        Assert.NotNull(foreign);
        // Untouched: no role was added to the first account, and the second was not confirmed on the seeder's behalf.
        Assert.Equal(unconfirmed, (await site.RolesOfAsync(foreign)).Contains(AppRoles.Student));
        Assert.Equal(!unconfirmed, foreign.EmailConfirmed);
        Assert.Contains(site.Events, e => e.Level == LogEventLevel.Warning &&
            e.MessageTemplate.Text.Contains("Demo account skipped", StringComparison.Ordinal));
    }
}
