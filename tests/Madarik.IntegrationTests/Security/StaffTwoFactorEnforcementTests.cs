using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Staff 2FA is required in the staff workspaces only: the old "/instructor" prefix check also caught the public
/// /instructors directory. On SignalR the connection is refused at negotiate (HubAccess policy) and an open one gets a
/// stable error code on every call.
/// </summary>
public sealed class StaffTwoFactorEnforcementTests
{
    private const string Password = "Str0ng!Passw0rd#2026";

    private sealed class ProductionEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Production";
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static readonly IConfiguration NoOverride = new ConfigurationBuilder().Build();

    private static ClaimsPrincipal Staff(string userId, string role, bool signedInWithMfa = false)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, userId), new(ClaimTypes.Role, role)];
        if (signedInWithMfa)
            claims.Add(new Claim("amr", "mfa"));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private static async Task<bool> PassesFilterAsync(IdentityTestHost host, ClaimsPrincipal user, string? area)
    {
        var http = new DefaultHttpContext { RequestServices = host.Services, User = user };
        var routeData = new RouteData();
        if (area is not null)
            routeData.Values["area"] = area;
        var actionContext = new ActionContext(http, routeData, new ActionDescriptor());
        var context = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controller: new object());
        var reached = false;

        await new RequireStaffTwoFactorFilter(host.Users, NoOverride, new ProductionEnvironment(), new TwoFactorStatusCache(TimeProvider.System))
            .OnActionExecutionAsync(context, () =>
            {
                reached = true;
                return Task.FromResult(new ActionExecutedContext(actionContext, [], new object()));
            });

        if (!reached)
            Assert.Equal("/account/security?required=true", Assert.IsType<RedirectResult>(context.Result).Url);
        return reached;
    }

    [Fact]
    public async Task StaffWithout2Fa_IsSentToSecurity_OnlyInsideTheAdminAndInstructorAreas()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var instructor = Staff(host.User.Id, AppRoles.Instructor);

        Assert.False(await PassesFilterAsync(host, instructor, "Instructor"));
        Assert.False(await PassesFilterAsync(host, Staff(host.User.Id, AppRoles.Admin), "Admin"));
        Assert.True(await PassesFilterAsync(host, instructor, area: null));   // public pages, /instructors included
        Assert.True(await PassesFilterAsync(host, instructor, "Student"));
    }

    [Fact]
    public async Task StaffWith2Fa_AndStudents_PassTheWorkspaceFilter()
    {
        var host = await IdentityTestHost.CreateAsync(Password);

        Assert.True(await PassesFilterAsync(host, Staff(host.User.Id, AppRoles.Instructor, signedInWithMfa: true), "Instructor"));
        Assert.True(await PassesFilterAsync(host, Staff(host.User.Id, AppRoles.Student), "Admin"));

        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        Assert.True(await PassesFilterAsync(host, Staff(host.User.Id, AppRoles.Instructor), "Instructor"));
    }

    private static async Task<bool> PassesHubAccessAsync(IdentityTestHost host, ClaimsPrincipal user, IConfiguration configuration)
    {
        var gate = new StaffTwoFactorGate(configuration, new ProductionEnvironment(), host.Users, new TwoFactorStatusCache(TimeProvider.System));
        var requirement = new HubAccessRequirement();
        var context = new AuthorizationHandlerContext([requirement], user, resource: null);
        await new HubAccessHandler(gate).HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task StudentsAndStaffWhoseAccountHasTwoFactor_PassHubAccess()
    {
        var host = await IdentityTestHost.CreateAsync(Password);

        Assert.True(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Student), NoOverride));
        Assert.False(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Instructor), NoOverride));

        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        Assert.True(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Admin), NoOverride));
        Assert.True(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Instructor, signedInWithMfa: true), NoOverride));
    }

    [Fact]
    public async Task HubAccess_DoesNotTrustTheMfaClaim_WhenTheAccountHasNoTwoFactor()
    {
        // A cookie (or an open connection) from a two-factor sign-in still says amr=mfa after 2FA is turned off.
        var host = await IdentityTestHost.CreateAsync(Password);

        Assert.False(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Instructor, signedInWithMfa: true), NoOverride));
        Assert.False(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Admin, signedInWithMfa: true), NoOverride));
    }

    [Fact]
    public async Task StaffPages_StillTrustTheMfaClaim_WhichTheSecurityStampCheckRenews()
    {
        // Pages keep the cheap path: the cookie is re-issued without amr=mfa when 2FA is turned off (and other devices'
        // cookies fail the security-stamp check), unlike a hub connection that keeps its claims while it stays open.
        var host = await IdentityTestHost.CreateAsync(Password);

        Assert.True(await PassesFilterAsync(host, Staff(host.User.Id, AppRoles.Instructor, signedInWithMfa: true), "Instructor"));
    }

    [Fact]
    public void ATwoFactorAnswerReadBeforeItWasTurnedOff_IsNotRemembered()
    {
        const string userId = "staff-1";
        var cache = new TwoFactorStatusCache(TestClock.New());

        // A request reads "2FA on", then the account turns it off (Forget) before the request stores its answer.
        var readGeneration = cache.Generation;
        cache.Forget(userId);
        cache.RememberEnabled(userId, readGeneration);

        Assert.False(cache.IsKnownEnabled(userId));

        // A read that started after the change is remembered as usual.
        cache.RememberEnabled(userId, cache.Generation);
        Assert.True(cache.IsKnownEnabled(userId));
    }

    [Fact]
    public async Task StaffWithout2Fa_PassesHubAccess_WhenEnforcementIsOff()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var off = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:EnforceStaffTwoFactor"] = "false" })
            .Build();

        Assert.True(await PassesHubAccessAsync(host, Staff(host.User.Id, AppRoles.Admin), off));
    }

    [Fact]
    public async Task RememberedDeviceStaff_HaveTheirTwoFactorAnswerCachedForAMinute_OnlyWhenItIsOn()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var clock = TestClock.New();
        var gate = new StaffTwoFactorGate(NoOverride, new ProductionEnvironment(), host.Users, new TwoFactorStatusCache(clock));
        var staff = Staff(host.User.Id, AppRoles.Admin);   // no amr=mfa: signed in through a remembered device

        Assert.True(await gate.MustTurnItOnAsync(staff));    // "off" is never cached...
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        Assert.False(await gate.MustTurnItOnAsync(staff));   // ...so turning it on is seen at once

        // Turned off without this server hearing of it: the "on" answer is kept for at most a minute.
        await host.Users.SetTwoFactorEnabledAsync(host.User, false);
        Assert.False(await gate.MustTurnItOnAsync(staff));
        clock.Advance(TwoFactorStatusCache.Lifetime);
        Assert.True(await gate.MustTurnItOnAsync(staff));
    }

    private sealed class Caller(ClaimsPrincipal user) : HubCallerContext
    {
        public override string ConnectionId => "conn-1";
        public override string? UserIdentifier => user.FindFirstValue(ClaimTypes.NameIdentifier);
        public override ClaimsPrincipal? User => user;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }

    private sealed class ProbeHub : Hub;

    [Fact]
    public async Task OpenConnection_OfStaffWithout2Fa_GetsTheStableCodeOnEveryCall()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var services = new ServiceCollection()
            .AddSingleton(host.Users)
            .AddSingleton(NoOverride)
            .AddSingleton<IWebHostEnvironment>(new ProductionEnvironment())
            .AddSingleton(new TwoFactorStatusCache(TimeProvider.System))
            .AddScoped<StaffTwoFactorGate>()
            .BuildServiceProvider();
        var caller = new Caller(Staff(host.User.Id, AppRoles.Instructor));
        var invocation = new HubInvocationContext(caller, services, new ProbeHub(),
            typeof(object).GetMethod(nameof(ToString))!, []);
        var reached = false;
        ValueTask<object?> Next(HubInvocationContext _)
        {
            reached = true;
            return ValueTask.FromResult<object?>(null);
        }

        var refused = await Assert.ThrowsAsync<HubException>(() => new StaffTwoFactorHubFilter().InvokeMethodAsync(invocation, Next).AsTask());
        Assert.Equal(StaffTwoFactorHubFilter.RequiredCode, refused.Message);
        Assert.False(reached);

        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        await new StaffTwoFactorHubFilter().InvokeMethodAsync(invocation, Next);
        Assert.True(reached);
    }

    [Fact]
    public async Task AConnectionOpenedWithASecondFactor_IsRefused_OnceTheAccountTurnsTwoFactorOff()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var twoFactorStatus = new TwoFactorStatusCache(TimeProvider.System);
        var services = new ServiceCollection()
            .AddSingleton(host.Users)
            .AddSingleton(NoOverride)
            .AddSingleton<IWebHostEnvironment>(new ProductionEnvironment())
            .AddSingleton(twoFactorStatus)
            .AddScoped<StaffTwoFactorGate>()
            .BuildServiceProvider();
        // The connection's claims were captured at connect, after a sign-in with a code.
        var caller = new Caller(Staff(host.User.Id, AppRoles.Admin, signedInWithMfa: true));
        var invocation = new HubInvocationContext(caller, services, new ProbeHub(), typeof(object).GetMethod(nameof(ToString))!, []);
        static ValueTask<object?> Next(HubInvocationContext _) => ValueTask.FromResult<object?>(null);

        await new StaffTwoFactorHubFilter().InvokeMethodAsync(invocation, Next);

        // Turned off from the security page, which forgets the cached answer on this server.
        await host.Users.SetTwoFactorEnabledAsync(host.User, false);
        twoFactorStatus.Forget(host.User.Id);

        var refused = await Assert.ThrowsAsync<HubException>(() => new StaffTwoFactorHubFilter().InvokeMethodAsync(invocation, Next).AsTask());
        Assert.Equal(StaffTwoFactorHubFilter.RequiredCode, refused.Message);
    }
}
