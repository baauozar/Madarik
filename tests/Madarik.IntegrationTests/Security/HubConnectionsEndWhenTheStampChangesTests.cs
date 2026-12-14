using System.Security.Claims;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Realtime;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The cookie handler re-checks the security stamp on page requests only; an open WebSocket makes none. A session
/// cutoff that never reached this server (issued during a Redis outage by a server that then restarted) left the
/// connection open for hours. The sweep compares each connection's stamp with the account's and aborts the stale ones.
/// </summary>
public sealed class HubConnectionsEndWhenTheStampChangesTests
{
    private static readonly string StampClaim = new IdentityOptions().ClaimsIdentity.SecurityStampClaimType;

    private sealed class Connection(string userId, string? stamp) : HubCallerContext
    {
        public bool Aborted { get; private set; }
        public override string ConnectionId { get; } = Guid.NewGuid().ToString("N");
        public override string? UserIdentifier => userId;
        public override ClaimsPrincipal? User { get; } = new(new ClaimsIdentity(
            stamp is null ? [new Claim(ClaimTypes.NameIdentifier, userId)] : [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(StampClaim, stamp)], "Test"));
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() => Aborted = true;
    }

    private static (HubSecurityStampSweep Sweep, HubSessionRegistry Hubs, IServiceProvider Services) Arrange()
    {
        var dbName = $"Sweep_{Guid.NewGuid():N}";
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName))
            .BuildServiceProvider();
        var hubs = new HubSessionRegistry();
        var sweep = new HubSecurityStampSweep(hubs, services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new IdentityOptions()), TestClock.New(), NullLogger<HubSecurityStampSweep>.Instance);
        return (sweep, hubs, services);
    }

    private static async Task AddUserAsync(IServiceProvider services, string id, string stamp)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Add(new ApplicationUser { Id = id, UserName = id, Email = $"{id}@academy.test", SecurityStamp = stamp });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AConnectionWithAnOldStamp_IsAborted_TheCurrentOnesStay()
    {
        var (sweep, hubs, services) = Arrange();
        await AddUserAsync(services, "demoted-admin", "stamp-after-the-role-removal");
        await AddUserAsync(services, "student", "student-stamp");
        var stale = new Connection("demoted-admin", "stamp-before-the-role-removal");
        var current = new Connection("student", "student-stamp");
        hubs.Add(stale);
        hubs.Add(current);

        Assert.Equal(1, await sweep.SweepAsync(CancellationToken.None));

        Assert.True(stale.Aborted);
        Assert.False(current.Aborted);
        Assert.Equal(1, hubs.Count);
    }

    [Fact]
    public async Task AConnectionOfAnAccountThatIsGone_IsAborted()
    {
        var (sweep, hubs, _) = Arrange();
        var orphan = new Connection("deleted-user", "any-stamp");
        hubs.Add(orphan);

        Assert.Equal(1, await sweep.SweepAsync(CancellationToken.None));
        Assert.True(orphan.Aborted);
    }

    /// <summary>A cookie with no stamp claim is left to the session cutoffs: the sweep never guesses.</summary>
    [Fact]
    public async Task AConnectionWithoutAStampClaim_IsLeftAlone()
    {
        var (sweep, hubs, services) = Arrange();
        await AddUserAsync(services, "legacy", "stamp");
        var legacy = new Connection("legacy", stamp: null);
        hubs.Add(legacy);

        Assert.Equal(0, await sweep.SweepAsync(CancellationToken.None));
        Assert.False(legacy.Aborted);
    }
}
