using Madarik.Infrastructure.Email;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Two live-deployment gaps from the security probe. The antiforgery cookie kept a plain name, so a sibling subdomain could
/// plant a known token pair; it now has the __Host- prefix (Secure, Path=/, no Domain) like the sign-in cookie. And a
/// public base URL whose host AllowedHosts refused started fine, then every canonical, sitemap, email and certificate link
/// answered 400; startup now refuses with a clear message.
/// </summary>
public sealed class LiveDeploymentCookiesAndHostsTests
{
    private static AntiforgeryOptions AntiforgeryOf(string environment, bool testHost = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["DataProtection:AllowUnprotectedKeys"] = "true";
        if (testHost)
            builder.Configuration[DeploymentEnvironment.TestHostKey] = "true";
        builder.Services.AddAntiforgery(o => o.Cookie.Name = "Madarik.Antiforgery");   // as SiteServiceRegistration does

        builder.AddServerHardening();

        using var services = builder.Services.BuildServiceProvider();
        return services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
    }

    private static Microsoft.AspNetCore.Mvc.CookieTempDataProviderOptions TempDataOf(string environment, bool testHost = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["DataProtection:AllowUnprotectedKeys"] = "true";
        if (testHost)
            builder.Configuration[DeploymentEnvironment.TestHostKey] = "true";
        builder.Services.AddControllersWithViews();

        builder.AddServerHardening();

        using var services = builder.Services.BuildServiceProvider();
        return services.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.CookieTempDataProviderOptions>>().Value;
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ALiveDeployment_UsesAHostOnlySecureTempDataCookie(string environment)
    {
        var options = TempDataOf(environment);

        Assert.Equal("__Host-Madarik.TempData", options.Cookie.Name);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.Equal("/", options.Cookie.Path);
        Assert.Null(options.Cookie.Domain);
    }

    [Fact]
    public void Development_AndTheTestHost_KeepTheDefaultTempDataCookie()
    {
        Assert.Equal(Microsoft.AspNetCore.Mvc.ViewFeatures.CookieTempDataProvider.CookieName, TempDataOf("Development").Cookie.Name);
        Assert.Equal(Microsoft.AspNetCore.Mvc.ViewFeatures.CookieTempDataProvider.CookieName,
            TempDataOf(DeploymentEnvironment.Testing, testHost: true).Cookie.Name);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ALiveDeployment_UsesAHostOnlySecureAntiforgeryCookie(string environment)
    {
        var options = AntiforgeryOf(environment);

        Assert.Equal("__Host-Madarik.Antiforgery", options.Cookie.Name);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.Equal("/", options.Cookie.Path);
        Assert.Null(options.Cookie.Domain);
    }

    [Fact]
    public void Development_AndTheTestHost_KeepThePlainCookie()
    {
        Assert.Equal("Madarik.Antiforgery", AntiforgeryOf("Development").Cookie.Name);
        Assert.Equal("Madarik.Antiforgery", AntiforgeryOf(DeploymentEnvironment.Testing, testHost: true).Cookie.Name);
    }

    /// <summary>The language cookie written by the switch on a plain-http request of a host in that environment, and the name the language provider reads.</summary>
    private static (string SetCookie, string ProviderName) CultureCookieOf(string environment, bool testHost = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["DataProtection:AllowUnprotectedKeys"] = "true";
        if (testHost)
            builder.Configuration[DeploymentEnvironment.TestHostKey] = "true";
        builder.AddServerHardening();
        using var services = builder.Services.BuildServiceProvider();
        var cultureCookie = services.GetRequiredService<CultureCookie>();
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";

        cultureCookie.Append(context, "en", DateTimeOffset.UnixEpoch);

        var provider = SitePipelineExtensions.SiteLocalizationOptions(cultureCookie)
            .RequestCultureProviders.OfType<CookieRequestCultureProvider>().Single();
        return (context.Response.Headers.SetCookie.ToString(), provider.CookieName);
    }

    /// <summary>
    /// Security review of audit item 12 (SEC-02): the language cookie kept ASP.NET's plain name, so a sibling subdomain could
    /// plant a language for the visitor. A live deployment names it __Host-Madarik.Culture (Secure, Path=/, no Domain) like
    /// the session, antiforgery and TempData cookies, and the language provider reads that name.
    /// </summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ALiveDeployment_UsesAHostOnlySecureLanguageCookie(string environment)
    {
        var (setCookie, providerName) = CultureCookieOf(environment);

        Assert.Equal("__Host-Madarik.Culture", providerName);
        Assert.StartsWith("__Host-Madarik.Culture=", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Development_AndTheTestHost_KeepThePlainLanguageCookie()
    {
        foreach (var (setCookie, providerName) in new[] { CultureCookieOf("Development"), CultureCookieOf(DeploymentEnvironment.Testing, testHost: true) })
        {
            Assert.Equal(CookieRequestCultureProvider.DefaultCookieName, providerName);
            Assert.StartsWith(CookieRequestCultureProvider.DefaultCookieName + "=", setCookie, StringComparison.Ordinal);
            Assert.DoesNotContain("secure", setCookie, StringComparison.OrdinalIgnoreCase);   // plain http in Development
        }
    }

    [Theory]
    [InlineData("https://madarik.example", "madarik.example;www.madarik.example", true)]
    [InlineData("https://MADARIK.example:8443", "madarik.example", true)]
    [InlineData("https://learn.madarik.example", "*.madarik.example", true)]
    [InlineData("https://madarik.example", "*", true)]
    [InlineData("https://madarik.example", "", true)]
    [InlineData("https://madarik.example", "localhost", false)]
    [InlineData("https://madarik.example", "madarik.com;www.madarik.com", false)]
    [InlineData("https://evilmadarik.example", "*.madarik.example", false)]
    public void ThePublicHost_IsMatchedAsHostFilteringDoes(string baseUrl, string allowedHosts, bool allowed)
        => Assert.Equal(allowed, SitePipelineExtensions.PublicHostIsAllowed(baseUrl, allowedHosts));

    private static WebApplication LiveApp(
        string allowedHosts, string environment = "Production", string? smtpUser = "login@smtp-brevo.example",
        string? smtpPassword = "not-a-real-key", string? fromAddress = "noreply@madarik.example")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["App:PublicBaseUrl"] = "https://madarik.example";
        builder.Configuration["AllowedHosts"] = allowedHosts;
        builder.Configuration["Security:AttachmentSigningKey"] = new string('k', 40);
        builder.Configuration["Email:Smtp:User"] = smtpUser;
        builder.Configuration["Email:Smtp:Password"] = smtpPassword;
        builder.Configuration["Email:Smtp:FromAddress"] = fromAddress;
        return builder.Build();
    }

    [Theory]
    [InlineData(null, "key", "noreply@madarik.example", "Email:Smtp:User")]
    [InlineData("login", "", "noreply@madarik.example", "Email:Smtp:Password")]
    [InlineData("login", "key", " ", "Email:Smtp:FromAddress")]
    public async Task ALiveDeployment_WithoutItsMailSettings_DoesNotStart(string? user, string? password, string? from, string missingKey)
    {
        await using var app = LiveApp("madarik.example", smtpUser: user, smtpPassword: password, fromAddress: from);

        var error = Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
        Assert.Contains(missingKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALiveDeployment_WithoutAllowedHosts_DoesNotStart()
    {
        await using var app = LiveApp(allowedHosts: "");

        var error = Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
        Assert.Contains("AllowedHosts is empty", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("*")]
    [InlineData(" * ")]
    [InlineData("madarik.example;*")]
    public async Task LiveDeployment_RefusesWildcardAllowedHosts(string allowedHosts)
    {
        await using var app = LiveApp(allowedHosts);

        var error = Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
        Assert.Contains("AllowedHosts", error.Message, StringComparison.Ordinal);
        Assert.Contains("*", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_NeedsNoMailSettings()
    {
        await using var app = LiveApp("madarik.example", "Development", smtpUser: null, smtpPassword: null, fromAddress: null);

        app.EnsureRequiredSettings([]);
    }

    [Fact]
    public void TheSenderAddress_HasNoBuiltInDefault() => Assert.Equal(string.Empty, new EmailOptions().FromAddress);

    [Theory]
    [InlineData(null, "https://madarik.example/", "madarik.example")]
    [InlineData("shop.example", "https://madarik.example/", "shop.example")]
    [InlineData(" ", null, null)]
    [InlineData(null, "not a url", null)]
    [InlineData(null, "https://bücher.example/", "xn--bcher-kva.example")]
    [InlineData(null, "https://madarik.example:8443/", "madarik.example")]
    public void TheContainerHealthCheck_SendsTheHostOfTheDeployment(string? healthCheckHost, string? publicBaseUrl, string? expected)
        => Assert.Equal(expected, ContainerHealthCheck.HostHeader(healthCheckHost, publicBaseUrl));

    [Fact]
    public async Task ALiveDeployment_WhoseAllowedHostsRefuseThePublicHost_DoesNotStart()
    {
        await using var app = LiveApp("localhost");

        var error = Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
        Assert.Contains("AllowedHosts", error.Message, StringComparison.Ordinal);
        Assert.Contains("https://madarik.example", error.Message, StringComparison.Ordinal);
    }

    private const string Encrypted = "Server=db;Database=x;User Id=app;Password=p;Encrypt=True";

    [Theory]
    [InlineData(Encrypted + ";TrustServerCertificate=True")]
    [InlineData(Encrypted + ";Trust Server Certificate=yes")]
    [InlineData(Encrypted + ";trustservercertificate=1")]
    [InlineData("Server=db;Database=x;Encrypt=false")]
    [InlineData("Server=db;Database=x;User Id=app;Password=p")]
    public async Task ALiveDeployment_WithAnUntrustedOrUnencryptedConnection_DoesNotStart(string connection)
    {
        await using var app = LiveApp("madarik.example");
        app.Configuration["ConnectionStrings:DefaultConnection"] = connection;

        var error = Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
        Assert.Contains("ConnectionStrings:DefaultConnection", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Encrypted)]
    [InlineData("Server=db;Database=x;Encrypt=Strict")]
    [InlineData("Server=db;Database=x;Encrypt=Mandatory;TrustServerCertificate=False")]
    public async Task ALiveDeployment_WithAnEncryptedValidatedConnection_Starts(string connection)
    {
        await using var app = LiveApp("madarik.example");
        app.Configuration["ConnectionStrings:DefaultConnection"] = connection;

        app.EnsureRequiredSettings(["10.0.0.0/8"]);
    }

    [Fact]
    public async Task TheExplicitOptOut_AllowsTrustingTheServerCertificate_ButStillNeedsEncryption()
    {
        await using var app = LiveApp("madarik.example");
        app.Configuration["Database:AllowUntrustedServerCertificate"] = "true";

        app.Configuration["ConnectionStrings:DefaultConnection"] = Encrypted + ";TrustServerCertificate=True";
        app.EnsureRequiredSettings(["10.0.0.0/8"]);

        app.Configuration["ConnectionStrings:DefaultConnection"] = "Server=db;Database=x;TrustServerCertificate=True";
        Assert.Throws<InvalidOperationException>(() => app.EnsureRequiredSettings(["10.0.0.0/8"]));
    }

    [Fact]
    public async Task Development_AllowsTheLocalDbConnectionString()
    {
        await using var app = LiveApp("madarik.example", "Development");
        app.Configuration["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\MSSQLLocalDB;Database=x;Trusted_Connection=True;TrustServerCertificate=True;";

        app.EnsureRequiredSettings([]);
    }

    [Fact]
    public async Task ALiveDeployment_ThatAllowsThePublicHost_Starts()
    {
        await using var app = LiveApp("localhost;madarik.example");

        app.EnsureRequiredSettings(["10.0.0.0/8"]);
    }

    [Fact]
    public void TheContainerHealthCheck_ReadsThePublicBaseUrlFromAnAppsettingsFile()
    {
        var dir = Directory.CreateTempSubdirectory("healthcheck");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "appsettings.json"), "{ \"App\": { \"PublicBaseUrl\": \"https://madarik.example:8443/\" } }");

            Assert.Equal("madarik.example", ContainerHealthCheck.HostHeader(ContainerHealthCheck.BuildConfiguration(dir.FullName)));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
