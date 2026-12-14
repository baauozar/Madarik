using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A live deployment names the sign-in cookie with the __Host- prefix (Secure, Path=/, no Domain), so a sibling subdomain
/// or a plain-http page cannot plant or overwrite it. Development and the test host run on plain http and keep the old name.
/// </summary>
public sealed class SignInCookieNameTests
{
    private const string OldName = "Madarik.Identity.Session";

    private static CookieAuthenticationOptions SignInCookieOf(string environment, bool testHost = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["DataProtection:AllowUnprotectedKeys"] = "true";
        if (testHost)
            builder.Configuration[DeploymentEnvironment.TestHostKey] = "true";
        builder.Services.AddAuthentication().AddCookie(IdentityConstants.ApplicationScheme);
        builder.Services.ConfigureApplicationCookie(o => o.Cookie.Name = OldName);   // as AddInfrastructureServices does

        builder.AddServerHardening();

        using var services = builder.Services.BuildServiceProvider();
        return services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ALiveDeployment_UsesAHostOnlySecureCookie(string environment)
    {
        var options = SignInCookieOf(environment);

        Assert.Equal("__Host-Madarik.Session", options.Cookie.Name);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.Equal("/", options.Cookie.Path);
        Assert.Null(options.Cookie.Domain);
    }

    [Fact]
    public void Development_KeepsItsName_AndSecureOnlyOverHttps()
    {
        var options = SignInCookieOf("Development");

        Assert.Equal(OldName, options.Cookie.Name);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, options.Cookie.SecurePolicy);
    }

    [Fact]
    public void TheTestHost_KeepsItsName()
        => Assert.Equal(OldName, SignInCookieOf(DeploymentEnvironment.Testing, testHost: true).Cookie.Name);
}
