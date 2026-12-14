using Madarik.Infrastructure.Realtime;
using Madarik.Infrastructure.Security;
using Madarik.WebUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The session cutoff store and tracker wired as the site wires them (AddSessionCutoffs: one registry of open hub
/// connections that every changed cutoff aborts from).
/// </summary>
public static class TestSessions
{
    public static SessionCutoffStore Store(TimeProvider clock, HubSessionRegistry? hubs = null, ILogger<SessionCutoffStore>? logger = null)
        => new ServiceCollection()
            .AddSingleton(clock)
            .AddSingleton(logger ?? NullLogger<SessionCutoffStore>.Instance)
            .AddSingleton(hubs ?? new HubSessionRegistry())
            .AddSessionCutoffs()
            .BuildServiceProvider()
            .GetRequiredService<SessionCutoffStore>();

    public static InMemoryActiveUserSessionTracker Tracker(TimeProvider clock, HubSessionRegistry? hubs = null)
        => new(clock, Store(clock, hubs));
}
