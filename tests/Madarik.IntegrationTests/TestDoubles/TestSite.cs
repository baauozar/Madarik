using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The whole site through the real Program.cs pipeline: environment "Testing" (no migrations, no Production proxy or
/// certificate checks), its own EF InMemory database, and no background jobs that need SQL Server. Subclasses add
/// settings and services through <see cref="ConfigureSettings"/> and <see cref="ConfigureServices"/>.
/// </summary>
public class TestSite : WebApplicationFactory<Program>
{
    private readonly string _database = $"Site_{Guid.NewGuid():N}";

    /// <summary>
    /// False (default): every Madarik hosted service is removed. True: only the three database jobs are, so the Redis
    /// subscribers and other in-process services still run.
    /// </summary>
    protected virtual bool KeepsNonDatabaseJobs => false;

    /// <summary>False keeps the client from storing cookies, so each request is a fresh visitor.</summary>
    protected virtual bool HandleCookies => true;

    /// <summary>"Testing" by default; "Development" runs the developer pipeline (developer exception page, no migrations on InMemory).</summary>
    protected virtual string EnvironmentName => "Testing";

    protected virtual void ConfigureSettings(IWebHostBuilder builder)
    {
    }

    protected virtual void ConfigureServices(IServiceCollection services)
    {
    }

    protected sealed override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting(DeploymentEnvironment.TestHostKey, "true");   // the test host; never set by a deployment
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=unused;Database=unused");
        builder.UseSetting("Security:AttachmentSigningKey", new string('k', 48));
        builder.UseSetting("AllowedHosts", "*");
        ConfigureSettings(builder);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<AppDbContext>));
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_database));

            foreach (var job in services.Where(d => d.ServiceType == typeof(IHostedService) && IsRemovedJob(d.ImplementationType)).ToList())
                services.Remove(job);

            ConfigureServices(services);
        });
    }

    private bool IsRemovedJob(Type? type) => KeepsNonDatabaseJobs
        ? type == typeof(OutboxProcessorBackgroundService) ||
          type == typeof(DatabaseHousekeepingBackgroundService) ||
          type == typeof(SensitiveDataProtectionUpgrade) ||
          type == typeof(PersonNameBidiCleanup) ||
          type == typeof(Madarik.Infrastructure.ShareImages.CourseShareImageWorker)
        : type?.Assembly.GetName().Name?.StartsWith("Madarik", StringComparison.Ordinal) == true;

    /// <summary>A browser on https://localhost that does not follow redirects, so tests see the real status codes.</summary>
    public HttpClient Visitor() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = HandleCookies
    });
}
