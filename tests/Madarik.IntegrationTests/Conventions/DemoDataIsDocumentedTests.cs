using Madarik.Infrastructure.Seeding;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

public sealed class DemoDataIsDocumentedTests
{
    [Fact]
    public void DemoDataOutsideDevelopment_IsDocumentedInTheReadme()
    {
        var readme = File.ReadAllText(Path.Combine(RepoPaths.Root, "README.md"));

        Assert.Contains("Seed:DemoData", readme, StringComparison.Ordinal);
        Assert.Contains(IdentitySeeder.AllowDemoDataOutsideDevelopmentKey, readme, StringComparison.Ordinal);
    }
}
