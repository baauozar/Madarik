using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The whole site (Program.cs pipeline, environment "Testing", EF InMemory) where a request signs in through headers:
/// who the user is and their role. Staff are signed in with MFA, so the staff two-factor gate lets them through.
/// </summary>
public class SignedInSite : TestSite
{
    private const string UserHeader = "X-Test-User";
    private const string RoleHeader = "X-Test-Role";
    private const string AccountClaimsHeader = "X-Test-Account-Claims";

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("Test", _ => { });
        services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = "Test");
    }

    /// <summary>A browser signed in as the user (cookies kept, redirects not followed).</summary>
    public HttpClient Browser(string userId, string role)
    {
        var client = Visitor();
        client.DefaultRequestHeaders.Add(UserHeader, userId);
        client.DefaultRequestHeaders.Add(RoleHeader, role);
        return client;
    }

    /// <summary>
    /// Like <see cref="Browser"/>, but the principal is the one the real sign-in builds for the account
    /// (IUserClaimsPrincipalFactory: email, both names), plus the role from the header.
    /// </summary>
    public HttpClient BrowserWithAccountClaims(string userId, string role)
    {
        var client = Browser(userId, role);
        client.DefaultRequestHeaders.Add(AccountClaimsHeader, "1");
        return client;
    }

    public async Task<string> CreateUserAsync(string fullNameEn = "", string fullNameAr = "", bool twoFactor = true)
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            TwoFactorEnabled = twoFactor,
            FullNameEn = fullNameEn,
            FullNameAr = fullNameAr
        };
        var created = await users.CreateAsync(user);
        Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(e => e.Description)));
        return user.Id;
    }

    public async Task<string> EmailOfAsync(string userId)
    {
        using var scope = Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId);
        return user?.Email ?? throw new InvalidOperationException($"no account {userId}");
    }

    public async Task<string> CreateInstructorWithProfileAsync()
    {
        var userId = await CreateUserAsync();
        await WithDbAsync(db =>
        {
            db.InstructorProfiles.Add(new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, userId));
            return db.SaveChangesAsync();
        });
        return userId;
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> work)
    {
        using var scope = Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>
    /// What a real sign-out does to the browser: the sign-in cookie is gone. The header sign-in has no cookie to delete,
    /// and its next request would otherwise arrive signed in, from the very session sign-out has just ended.
    /// </summary>
    public static void ForgetSignIn(HttpClient client)
    {
        client.DefaultRequestHeaders.Remove(UserHeader);
        client.DefaultRequestHeaders.Remove(RoleHeader);
        client.DefaultRequestHeaders.Remove(AccountClaimsHeader);
    }

    public static string AntiforgeryToken(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
        Assert.True(token.Success, "no antiforgery token on the page");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId))
                return AuthenticateResult.NoResult();

            List<Claim> claims =
            [
                new(ClaimTypes.NameIdentifier, userId.ToString()),
                new(ClaimTypes.Role, Request.Headers[RoleHeader].ToString()),
                new("amr", "mfa")
            ];
            if (Request.Headers.ContainsKey(AccountClaimsHeader))
            {
                var users = Context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.FindByIdAsync(userId.ToString()) ?? throw new InvalidOperationException($"no account {userId}");
                var account = await Context.RequestServices.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>().CreateAsync(user);
                claims.AddRange(account.Claims.Where(c => c.Type is not (ClaimTypes.NameIdentifier or ClaimTypes.Role)));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
        }
    }
}
