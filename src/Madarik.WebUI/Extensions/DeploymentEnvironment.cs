namespace Madarik.WebUI.Extensions;

/// <summary>
/// The one test for "refuse to start without ...": every environment except Development and the test host. The guards
/// used to check IsProduction(), so a Staging copy on real data started with unencrypted keys, no proxy trust and uploads
/// inside wwwroot, while the cookie and HSTS hardening (keyed on !IsDevelopment()) was on.
/// The test host is the environment "Testing" AND the setting <see cref="TestHostKey"/>, which only the integration
/// tests set in memory (UseSetting; not appsettings.Testing.json, which ships with the publish output): a QA server
/// that happens to be named "Testing" is a live deployment and gets every guard.
/// </summary>
public static class DeploymentEnvironment
{
    public const string Testing = "Testing";
    public const string TestHostKey = "Hosting:IsTestHost";

    public static bool IsLiveDeployment(this IHostEnvironment environment, IConfiguration configuration)
        => !environment.IsDevelopment() && !environment.IsTestHost(configuration);

    public static bool IsTestHost(this IHostEnvironment environment, IConfiguration configuration)
        => environment.IsEnvironment(Testing) && configuration.GetValue<bool>(TestHostKey);
}
