using System.Security.Claims;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>The dashboard sidebar showed «temp-admin@madari…» where the person's name belongs.</summary>
public sealed class DashboardShowsThePersonNotTheEmailTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task SignInPrincipal_CarriesBothNames()
    {
        using var scope = site.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullNameEn = "Sara Nasser", FullNameAr = "سارة ناصر" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        var principal = await scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>().CreateAsync(user);

        Assert.Equal("سارة ناصر", PersonNameClaims.For(principal, preferArabic: true));
        Assert.Equal("Sara Nasser", PersonNameClaims.For(principal, preferArabic: false));
    }

    [Fact]
    public void OneMissingLanguage_FallsBackToTheOther_AndNoNameGivesNull()
    {
        var onlyEnglish = new ClaimsPrincipal(new ClaimsIdentity([new Claim(PersonNameClaims.NameEn, "Omar")], "test"));
        Assert.Equal("Omar", PersonNameClaims.For(onlyEnglish, preferArabic: true));
        Assert.Null(PersonNameClaims.For(new ClaimsPrincipal(new ClaimsIdentity([], "test")), preferArabic: true));
    }

    [Theory]
    [InlineData("ar", "سارة ناصر")]
    [InlineData("en", "Sara Nasser")]
    public async Task Sidebar_PrintsTheNameInThePageLanguage_AndKeepsTheEmailForTheTooltip(string culture, string expected)
    {
        var userId = await site.CreateUserAsync("Sara Nasser", "سارة ناصر");
        var email = await site.EmailOfAsync(userId);
        using var browser = site.BrowserWithAccountClaims(userId, AppRoles.Student);

        var html = System.Net.WebUtility.HtmlDecode(await browser.GetStringAsync($"/student/dashboard?culture={culture}"));

        Assert.Contains($"<span class=\"who__name\" title=\"{email}\">{expected}</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"<span class=\"who__name\" title=\"{email}\">{email}</span>", html, StringComparison.Ordinal);
    }
}
