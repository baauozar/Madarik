using Madarik.Infrastructure;
using Madarik.Infrastructure.HumanCheck;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.TagHelpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The human check's settings: a live deployment refuses to start without both keys unless
/// Security:Turnstile:Enabled=false is set on purpose; Development without keys and the test host run with it off; and
/// with it off the widget renders nothing.
/// </summary>
public sealed class HumanCheckStartsOnlyWithItsKeysTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ALiveDeploymentWithoutTheKeys_DoesNotStart(string environment)
    {
        var options = OptionsFor(environment);

        var error = Assert.Throws<OptionsValidationException>(() => options.Value);
        Assert.Contains("Security:Turnstile:SiteKey", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AServerMerelyNamedTesting_IsALiveDeployment()
        => Assert.Throws<OptionsValidationException>(() => OptionsFor("Testing").Value);

    [Fact]
    public void ALiveDeployment_ThatTurnsTheCheckOffOnPurpose_Starts_WithTheCheckOff()
        => Assert.False(OptionsFor("Production", ("Security:Turnstile:Enabled", "false")).Value.IsOn);

    [Fact]
    public void ALiveDeploymentWithBothKeys_StartsWithTheCheckOn()
        => Assert.True(OptionsFor("Production", LiveKeys()).Value.IsOn);

    [Theory]
    [InlineData("Production", "1x0000000000000000000000000000000AA")]
    [InlineData("Production", "2x0000000000000000000000000000000AA")]
    [InlineData("Staging", "3x0000000000000000000000000000000AA")]
    public void LiveDeployment_RefusesCloudflareTestSecretKeys(string environment, string testSecret)
    {
        var error = Assert.Throws<OptionsValidationException>(() =>
            OptionsFor(environment, ("Security:Turnstile:SiteKey", LiveSiteKey), ("Security:Turnstile:SecretKey", testSecret)).Value);
        Assert.Contains("test keys", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1x00000000000000000000AA")]
    [InlineData("2x00000000000000000000AB")]
    [InlineData("3x00000000000000000000FF")]
    public void LiveDeployment_RefusesCloudflareTestSiteKeys(string testSiteKey)
        => Assert.Throws<OptionsValidationException>(() =>
            OptionsFor("Production", ("Security:Turnstile:SiteKey", testSiteKey), ("Security:Turnstile:SecretKey", LiveSecretKey)).Value);

    [Fact]
    public void ALiveDeploymentWithTestKeys_StartsOnlyWithTheCheckTurnedOffOnPurpose()
        => Assert.False(OptionsFor("Production", [.. Keys(), ("Security:Turnstile:Enabled", "false")]).Value.IsOn);

    [Fact]
    public void DevelopmentAndTheTestHost_KeepCloudflareTestKeysWorking()
    {
        Assert.True(OptionsFor("Development", Keys()).Value.UsesTestKeys);
        Assert.True(OptionsFor("Testing", [.. Keys(), (DeploymentEnvironment.TestHostKey, "true"), ("Security:Turnstile:Enabled", "true")]).Value.IsOn);
    }

    [Fact]
    public void ALiveDeploymentWithOnlyTheSiteKey_DoesNotStart()
        => Assert.Throws<OptionsValidationException>(() =>
            OptionsFor("Production", ("Security:Turnstile:SiteKey", TestHumanCheck.TestSiteKey)).Value);

    [Fact]
    public void DevelopmentWithoutKeys_RunsWithTheCheckOff()
        => Assert.False(OptionsFor("Development").Value.IsOn);

    [Fact]
    public void DevelopmentWithKeys_RunsWithTheCheckOn()
        => Assert.True(OptionsFor("Development", Keys()).Value.IsOn);

    [Fact]
    public void TheTestHost_LeavesTheCheckOff_EvenWithKeys()
        => Assert.False(OptionsFor("Testing", [.. Keys(), (DeploymentEnvironment.TestHostKey, "true")]).Value.IsOn);

    [Fact]
    public void TheTestHost_TurnsItOn_OnlyWhenATestAsks()
        => Assert.True(OptionsFor("Testing", [.. Keys(), (DeploymentEnvironment.TestHostKey, "true"), ("Security:Turnstile:Enabled", "true")]).Value.IsOn);

    [Fact]
    public void EnabledWithoutKeys_DoesNotStart_AnywhereEither()
        => Assert.Throws<OptionsValidationException>(() => OptionsFor("Development", ("Security:Turnstile:Enabled", "true")).Value);

    [Fact]
    public void TheOutagePolicy_DefaultsToAllow_AndReadsRefuse()
    {
        Assert.Equal(HumanCheckOutagePolicy.Allow, OptionsFor("Production", LiveKeys()).Value.OnOutage);
        Assert.Equal(HumanCheckOutagePolicy.Refuse,
            OptionsFor("Production", [.. LiveKeys(), ("Security:Turnstile:OnOutage", "Refuse")]).Value.OnOutage);
    }

    [Fact]
    public void WithTheCheckOff_TheWidgetRendersNothing()
    {
        var output = Render(TestHumanCheck.Options(on: false), "register");

        Assert.Null(output.TagName);
        Assert.Empty(output.Attributes);
    }

    [Fact]
    public void WithTheCheckOn_TheWidgetCarriesTheSiteKeyTheActionAndTheThemeSource()
    {
        var output = Render(TestHumanCheck.Options(on: true), "contact");

        Assert.Equal("div", output.TagName);
        Assert.True(output.Attributes.ContainsName("data-human-check"));
        Assert.Equal(TestHumanCheck.TestSiteKey, output.Attributes["data-sitekey"].Value);
        Assert.Equal("contact", output.Attributes["data-action"].Value);
        Assert.Equal(HumanCheckTagHelper.ThemeSource, output.Attributes["data-theme-source"].Value);
        Assert.DoesNotContain(output.Attributes, a => a.Value?.ToString()?.Contains(TestHumanCheck.TestSecretKey, StringComparison.Ordinal) == true);
    }

    private static TagHelperOutput Render(IOptions<TurnstileOptions> options, string action)
    {
        var context = new TagHelperContext("human-check", [], new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput("human-check", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        new HumanCheckTagHelper(options) { Action = action }.Process(context, output);
        return output;
    }

    // Shaped like a real widget's keys (they start with "0x4"); never used against Cloudflare.
    private const string LiveSiteKey = "0x4AAAAAAAsiteKeyForTests";
    private const string LiveSecretKey = "0x4AAAAAAAsecretKeyForTests";

    private static (string, string)[] LiveKeys() =>
    [
        ("Security:Turnstile:SiteKey", LiveSiteKey),
        ("Security:Turnstile:SecretKey", LiveSecretKey),
    ];

    private static (string, string)[] Keys() =>
    [
        ("Security:Turnstile:SiteKey", TestHumanCheck.TestSiteKey),
        ("Security:Turnstile:SecretKey", TestHumanCheck.TestSecretKey),
    ];

    private static IOptions<TurnstileOptions> OptionsFor(string environment, params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        foreach (var (key, value) in settings)
            builder.Configuration[key] = value;
        builder.AddValidatedSiteOptions();
        builder.Services.AddHumanCheckVerification(builder.Configuration);
        var app = builder.Build();
        return app.Services.GetRequiredService<IOptions<TurnstileOptions>>();
    }
}
