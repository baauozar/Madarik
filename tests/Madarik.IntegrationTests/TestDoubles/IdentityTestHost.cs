using System.Security.Claims;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.WebUI;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// Real Identity on InMemory with the same lockout and email confirmation rules as the site, with a ready HttpContext for an MVC controller.
/// </summary>
public sealed class IdentityTestHost
{
    public required IServiceProvider Services { get; init; }
    public required HttpContext Http { get; init; }
    public required UserManager<ApplicationUser> Users { get; init; }
    public required SignInManager<ApplicationUser> SignIn { get; init; }
    public required ApplicationUser User { get; init; }

    /// <summary>Makes Identity refuse account saves part-way through a multi-step change (off by default).</summary>
    public required SaveRefusals Refusals { get; init; }

    /// <summary>The session cutoffs and live-connection endings asked for through <see cref="SessionEnder"/>.</summary>
    public RecordingSessionCutoffs Cutoffs { get; } = new();
    public NoLiveSessions LiveSessions { get; } = new();

    /// <summary>The real session ender, recording into <see cref="Cutoffs"/> and <see cref="LiveSessions"/>.</summary>
    public AccountSessionEnder SessionEnder
        => new(Cutoffs, LiveSessions, Services.GetService<TimeProvider>() ?? TimeProvider.System);

    public Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> Localizer
        => Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>();

    /// <param name="authentication">Replaces the authenticator that does nothing (to read or record the sign-in cookie).</param>
    /// <param name="clock">The TimeProvider controllers read (MadarikControllerBase.UtcNow); none means the system clock.</param>
    /// <param name="sqlite">A SQLite database instead of InMemory, for tests that need real transactions.</param>
    public static async Task<IdentityTestHost> CreateAsync(
        string password, bool emailConfirmed = true, bool signedIn = true,
        IAuthenticationService? authentication = null, TimeProvider? clock = null,
        Madarik.IntegrationTests.Infrastructure.SqliteTestDatabase? sqlite = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(o => o.ResourcesPath = "Resources");
        services.AddHttpContextAccessor();
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment());
        var dbName = $"Identity_{Guid.NewGuid():N}";
        if (sqlite is null)
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        else
            services.AddScoped(_ => sqlite.NewContext());
        services.AddIdentity<ApplicationUser, IdentityRole>(o =>
            {
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.AllowedForNewUsers = true;
                o.SignIn.RequireConfirmedEmail = true;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddClaimsPrincipalFactory<PersonNameClaimsPrincipalFactory>()   // as the site registers it
            .AddSignInManager<StaffAwareSignInManager>();
        var refusals = new SaveRefusals();
        services.AddSingleton<IUserValidator<ApplicationUser>>(refusals);
        // Signing in writes a cookie: with no HTTP server, an authenticator that does nothing is enough.
        if (authentication is null)
            services.AddSingleton<IAuthenticationService, NoOpAuthenticationService>();
        else
            services.AddSingleton(authentication);
        if (clock is not null)
            services.AddSingleton(clock);

        var sp = services.BuildServiceProvider().CreateScope().ServiceProvider;
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "learner@test.local", Email = "learner@test.local", EmailConfirmed = emailConfirmed };
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(e => e.Description)));

        var http = new DefaultHttpContext
        {
            RequestServices = sp,
            User = signedIn
                ? new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id)], "Test"))
                : new ClaimsPrincipal(new ClaimsIdentity())
        };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");

        // IHttpContextAccessor relies on AsyncLocal, which does not flow back from this async method: we give SignInManager the context directly.
        var signIn = sp.GetRequiredService<SignInManager<ApplicationUser>>();
        signIn.Context = http;

        return new IdentityTestHost { Services = sp, Http = http, Users = users, SignIn = signIn, User = user, Refusals = refusals };
    }

    /// <summary>The real registration service on this host's account manager and its context (the test clock by default).</summary>
    public IdentityRegistrationService Registration(TimeProvider? clock = null)
        => new(Users, clock ?? TestClock.New(), Services.GetRequiredService<AppDbContext>());

    /// <summary>
    /// The account managers of a new request:a retry of a change runs in its own scope, never on the copy the failed
    /// attempt left behind (with its unsaved in-memory changes).
    /// </summary>
    public UserManager<ApplicationUser> UsersOfANewRequest()
        => Services.GetRequiredService<IServiceScopeFactory>().CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    /// <summary>
    /// A user validator that lets the next <c>n</c> account saves through and refuses every one after, like a concurrency
    /// failure in the middle of a change. Every UserManager save (update, token removal, stamp) runs the validators.
    /// </summary>
    public sealed class SaveRefusals : IUserValidator<ApplicationUser>
    {
        private int? _allowed;

        public void RefuseAfter(int saves) => _allowed = saves;

        public void Stop() => _allowed = null;

        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
        {
            if (_allowed is null)
                return Task.FromResult(IdentityResult.Success);
            if (_allowed-- > 0)
                return Task.FromResult(IdentityResult.Success);
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "ConcurrencyFailure", Description = "Refused by the test." }));
        }
    }

    /// <summary>
    /// Another request saves a change to the account (a new security stamp, so a new concurrency stamp). The copy that
    /// <see cref="Users"/> already tracks is now stale, and its next save is refused with a concurrency failure.
    /// </summary>
    public async Task ChangeElsewhereAsync()
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var copy = await users.FindByIdAsync(User.Id);
        Assert.True((await users.UpdateSecurityStampAsync(copy!)).Succeeded);
    }

    /// <summary>The account as saved, read through a new scope (the tracked copy may hold changes that were refused).</summary>
    public async Task<ApplicationUser> StoredAsync()
    {
        using var scope = Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(User.Id))!;
    }

    /// <summary>Binds the controller to this HttpContext with in-memory TempData and a substitute UrlHelper.</summary>
    public T Attach<T>(T controller) where T : Controller
    {
        controller.ControllerContext = new ControllerContext { HttpContext = Http };
        controller.TempData = new TempDataDictionary(Http, new InMemoryTempDataProvider());
        controller.Url = RecordingProxy<IUrlHelper>.Create();
        return controller;
    }

    private sealed class NoOpAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        private IDictionary<string, object> _values = new Dictionary<string, object>();
        public IDictionary<string, object> LoadTempData(HttpContext context) => _values;
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _values = values;
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Madarik.WebUI";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
