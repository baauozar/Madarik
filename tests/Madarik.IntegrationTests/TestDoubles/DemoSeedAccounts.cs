using Madarik.Infrastructure.Seeding;
using Madarik.Infrastructure.Seeding.Data;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The accounts IdentitySeeder would pass to the demo seeder: the demo student and every demo learner, with test ids.</summary>
internal static class DemoSeedAccounts
{
    public static DemoAccount Student { get; } = new("demo-student", "student@madarik.test", "Demo Student", "طالب تجريبي");

    public static IReadOnlyList<DemoAccount> Learners { get; } =
        DemoPeople.Learners.Select((l, i) => new DemoAccount($"demo-learner-{i + 1}", l.Email, l.NameEn, l.NameAr)).ToList();

    public static DemoAccounts All(string? instructorUserId = null) => new(instructorUserId, Student, Learners);
}
