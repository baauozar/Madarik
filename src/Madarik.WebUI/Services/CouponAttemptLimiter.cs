using System.Security.Claims;
using System.Threading.RateLimiting;
using Madarik.WebUI.Helpers;

namespace Madarik.WebUI.Services;

/// <summary>
/// Two coupon budgets, shared by the checkout preview and the payment (each tells whether a code is valid): one per account
/// (per network for a request without one) and one per network (IPv6 /64), so many accounts opened from one network cannot
/// multiply the guesses (SEC-20). A request needs both. A singleton, so the windows survive between requests; per server,
/// like the other ASP.NET limits.
/// </summary>
public sealed class CouponAttemptLimiter(int permitLimit, int networkPermitLimit) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _accounts = Create(permitLimit);
    private readonly PartitionedRateLimiter<string> _networks = Create(networkPermitLimit);

    private static PartitionedRateLimiter<string> Create(int limit) => PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));

    /// <summary>
    /// Takes one attempt from the caller's account and network budgets; the lease says whether it was granted. The network
    /// partition lives only in memory, so it is the plain address, as in the other limiters.
    /// </summary>
    public RateLimitLease Acquire(HttpContext httpContext)
    {
        var network = SecuritySanitizer.GetRateLimitPartition(httpContext);
        var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var accountKey = string.IsNullOrWhiteSpace(userId) ? $"coupon:ip:{network}" : $"coupon:user:{userId}";

        // An account that is already out of attempts is refused before the network is touched, so its refused requests
        // never eat the budget of the other people on that network. A fixed window cannot give a permit back, so the
        // account is checked first and the network is taken before the account's own permit. The check and the take are not
        // one atomic step, so a burst of parallel requests can over-count the network by a few permits; that bounded
        // error only makes the limit stricter, and it is accepted.
        if (_accounts.GetStatistics(accountKey)?.CurrentAvailablePermits == 0)
            return _accounts.AttemptAcquire(accountKey);

        var networkLease = _networks.AttemptAcquire($"coupon:net:{network}");
        if (!networkLease.IsAcquired)
            return networkLease;
        networkLease.Dispose();

        return _accounts.AttemptAcquire(accountKey);
    }

    public void Dispose()
    {
        _accounts.Dispose();
        _networks.Dispose();
    }
}
