using Madarik.Infrastructure.Realtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Madarik.Infrastructure.Security;

public static class SessionCutoffServiceCollectionExtensions
{
    /// <summary>
    /// Singletons: the open hub connections and the session cutoffs (every request reads them), wired so a cutoff that
    /// changes aborts the matching connections. TryAdd: both AddInfrastructureServices and AddRedisSharedState call it.
    /// </summary>
    public static IServiceCollection AddSessionCutoffs(this IServiceCollection services)
    {
        services.TryAddSingleton<HubSessionRegistry>();
        services.TryAddSingleton(sp =>
        {
            var cutoffs = ActivatorUtilities.CreateInstance<SessionCutoffStore>(sp);
            sp.GetRequiredService<HubSessionRegistry>().AbortOnNewCutoffs(cutoffs);
            return cutoffs;
        });
        return services;
    }
}
