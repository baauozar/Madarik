using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Seeding;

public static class IdentitySeeder
{
    /// <summary>The second switch (besides Seed:DemoData) that lets a non-Development host seed the demo catalogue.</summary>
    public const string AllowDemoDataOutsideDevelopmentKey = "Seed:AllowDemoDataOutsideDevelopment";

    public static async Task SeedAllAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var env = provider.GetRequiredService<IHostEnvironment>();
        var config = provider.GetRequiredService<IConfiguration>();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("IdentitySeeder");
        var context = provider.GetRequiredService<AppDbContext>();
        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var nowUtc = provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

        // 1. Migrate ONLY in Development; never use EnsureCreatedAsync or auto-migrate in Production.
        // IsRelational: the site tests run the Development pipeline on an InMemory database, which has no migrations.
        if (env.IsDevelopment() && context.Database.IsRelational())
        {
            await context.Database.MigrateAsync(ct);
        }

        // 2. Ensure core RBAC roles exist
        string[] roles = [AppRoles.Admin, AppRoles.Instructor, AppRoles.Student];
        foreach (var roleName in roles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole(roleName));
                if (!roleResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to create role '{roleName}': {string.Join(", ", roleResult.Errors.Select(e => e.Description))}");
                }
            }
        }

        // 3. Create initial Admin ONLY if no user in role Admin exists, reading strictly from Configuration/Secrets.
        var existingAdmins = await userManager.GetUsersInRoleAsync(AppRoles.Admin);
        if (existingAdmins.Count == 0)
        {
            var adminEmail = config["Seed:AdminEmail"];
            var adminPassword = config["Seed:AdminPassword"];

            if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
            {
                var adminUser = new ApplicationUser
                {
                    UserName = adminEmail.Trim(),
                    Email = adminEmail.Trim(),
                    FullNameEn = "System Administrator",
                    FullNameAr = "مدير النظام",
                    EmailConfirmed = true,
                    CreatedAtUtc = nowUtc
                };

                var createAdminResult = await userManager.CreateAsync(adminUser, adminPassword);
                if (!createAdminResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to seed initial Admin account: {string.Join(", ", createAdminResult.Errors.Select(e => e.Description))}");
                }

                IdentityResults.Check(await userManager.AddToRoleAsync(adminUser, AppRoles.Admin));
                logger.LogInformation("Initial administrator account created from configuration.");
            }
            else
            {
                logger.LogWarning("No Admin user exists and Seed:AdminEmail / Seed:AdminPassword were not provided in configuration.");
            }
        }

        // 4. Seed the demo catalogue and demo accounts: in Development with Seed:DemoData=true, and outside Development only
        // with the second, explicit opt-in Seed:AllowDemoDataOutsideDevelopment=true (a portfolio showcase on a live host).
        var seedDemoData = config.GetValue<bool>("Seed:DemoData");
        var outsideDevelopment = !env.IsDevelopment();
        var allowDemo = seedDemoData && (!outsideDevelopment || config.GetValue<bool>(AllowDemoDataOutsideDevelopmentKey));
        if (seedDemoData && !allowDemo)
        {
            logger.LogInformation("Seed:DemoData is true but demo data is seeded outside Development only with {Key}=true; skipped.",
                AllowDemoDataOutsideDevelopmentKey);
        }

        if (allowDemo)
        {
            if (outsideDevelopment)
            {
                logger.LogWarning(
                    "Demo data is being seeded outside Development ({Key}=true): a fictional catalogue and, only when Seed:StudentEmail and " +
                    "Seed:StudentPassword are set, one demo student. No demo instructor or admin account is created. Turn the option off for a real site.",
                    AllowDemoDataOutsideDevelopmentKey);
            }

            var instructorEmail = config["Seed:InstructorEmail"];
            var instructorPassword = config["Seed:InstructorPassword"];
            var studentEmail = config["Seed:StudentEmail"];
            var studentPassword = config["Seed:StudentPassword"];

            string? instructorUserId = null;
            DemoAccount? student = null;

            // Staff logins must follow the staff 2FA rule, which Development relaxes: outside Development no demo instructor is made.
            if (!outsideDevelopment && !string.IsNullOrWhiteSpace(instructorEmail) && !string.IsNullOrWhiteSpace(instructorPassword))
            {
                var profile = DemoPeople.Instructors.Single(i => i.Key == DemoPeople.AccountInstructorKey);
                var instUser = await CreateDemoUserIfMissingAsync(
                    userManager, instructorEmail, instructorPassword, profile.NameEn, profile.NameAr, AppRoles.Instructor, nowUtc,
                    outsideDevelopment, logger);
                instructorUserId = instUser?.Id;
            }

            if (!string.IsNullOrWhiteSpace(studentEmail) && !string.IsNullOrWhiteSpace(studentPassword))
            {
                var stuUser = await CreateDemoUserIfMissingAsync(
                    userManager, studentEmail, studentPassword, "Demo Student", "طالب تجريبي", AppRoles.Student, nowUtc,
                    outsideDevelopment, logger);
                if (stuUser is not null)
                    student = new DemoAccount(stuUser.Id, stuUser.Email ?? studentEmail.Trim(), stuUser.FullNameEn, stuUser.FullNameAr);
            }

            // Learners who enrol, review and comment in the demo: no password (they cannot sign in) and a reserved .test
            // address, so nothing is ever sent to a real mailbox.
            var learners = new List<DemoAccount>();
            foreach (var learner in DemoPeople.Learners)
            {
                var user = await CreateDemoUserIfMissingAsync(
                    userManager, learner.Email, password: null, learner.NameEn, learner.NameAr, AppRoles.Student, nowUtc.AddDays(-learner.JoinedDaysAgo),
                    outsideDevelopment, logger);
                if (user is null)
                    continue;
                learners.Add(new DemoAccount(user.Id, learner.Email, learner.NameEn, learner.NameAr));
            }

            await DatabaseSeeder.SeedDemoContentAsync(context, new DemoAccounts(instructorUserId, student, learners), nowUtc, ct);
        }
    }

    /// <param name="password">null = an account with no password, which cannot sign in (the demo learners).</param>
    /// <returns>The demo user, or null when, outside Development, the address already belongs to an account this seeder did not
    /// make (no such role, or an unconfirmed email): a pre-registered account is never adopted and given a role.</returns>
    private static async Task<ApplicationUser?> CreateDemoUserIfMissingAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        string? password,
        string fullNameEn,
        string fullNameAr,
        string role,
        DateTime createdAtUtc,
        bool outsideDevelopment,
        ILogger logger)
    {
        var existingUser = await userManager.FindByEmailAsync(email.Trim());
        if (existingUser is not null)
        {
            if (outsideDevelopment && (!existingUser.EmailConfirmed || !await userManager.IsInRoleAsync(existingUser, role)))
            {
                logger.LogWarning("Demo account skipped: an existing account uses a demo address but is not a confirmed {Role} account.", role);
                return null;
            }
            // Never reset an existing user's password
            if (!await userManager.IsInRoleAsync(existingUser, role))
            {
                IdentityResults.Check(await userManager.AddToRoleAsync(existingUser, role));
            }
            return existingUser;
        }

        var user = new ApplicationUser
        {
            UserName = email.Trim(),
            Email = email.Trim(),
            FullNameEn = fullNameEn,
            FullNameAr = fullNameAr,
            EmailConfirmed = true,
            CreatedAtUtc = createdAtUtc
        };

        var result = password is null
            ? await userManager.CreateAsync(user)
            : await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create demo user: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        IdentityResults.Check(await userManager.AddToRoleAsync(user, role));
        return user;
    }
}
