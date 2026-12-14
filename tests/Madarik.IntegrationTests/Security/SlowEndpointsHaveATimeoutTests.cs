using System.Reflection;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// CSV exports, the admin snapshot and certificate PDFs are cancelled after 30 seconds ("slow" request timeout): a slow
/// export can no longer hold a server thread and a database connection for minutes.
/// </summary>
public sealed class SlowEndpointsHaveATimeoutTests
{
    public static TheoryData<string> SlowRoutes =>
    [
        "/admin/activity/export-csv",
        "/admin/auditandfinance/export-csv",
        "/admin/enrollments/export-csv",
        "/admin/maintenance/export-snapshot",
        "/instructor/analytics/export-csv",
        "/verify/{certificateCode}/pdf"
    ];

    [Theory]
    [MemberData(nameof(SlowRoutes))]
    public void ExportsAndPdfs_UseTheSlowRequestTimeout(string route)
    {
        var action = typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.AspNetCore.Mvc.Controller).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Single(m => m.GetCustomAttributes<HttpMethodAttribute>().Any(a => a.Template == route));

        var timeout = action.GetCustomAttribute<RequestTimeoutAttribute>();
        Assert.NotNull(timeout);
        Assert.Equal(SiteServiceRegistration.SlowRequestPolicy, timeout.PolicyName);
    }

    [Fact]
    public void TheTimeoutMiddleware_RunsAfterRouting_SoItSeesTheEndpoint()
    {
        var program = File.ReadAllText(RepoPaths.WebUi("Program.cs"));
        var routing = program.IndexOf("app.UseRouting();", StringComparison.Ordinal);
        var timeouts = program.IndexOf("app.UseRequestTimeouts();", StringComparison.Ordinal);

        Assert.True(routing > 0 && timeouts > routing);
    }
}
